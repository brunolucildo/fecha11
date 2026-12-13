# 0033 — Assinatura do organizador: porta de gateway, estado espelhado, webhook seguro e direito por prazo

- **Status:** aceito (Bruno Silva, 2026-12-13)
- **Data:** 2026-12-13

## Contexto

A spec `0029-organizer-subscription-plans` pede um plano de organizador: partidas simultâneas ilimitadas e destaque na busca para assinantes, limite para quem não assina, cancelamento e degradação em falha de pagamento. Decisões do responsável (2026-12-13): porta `IBillingGateway` + fake agora e adaptador real do Stripe em outra spec (sem chave nem rede no ambiente de desenvolvimento); limite de **3** partidas ativas só bloqueando criar; preço configurável sem valor no código; assinante primeiro **dentro** da ordenação escolhida, com selo "Destaque"; e a funcionalidade fica **desligada em produção** (`Billing:Provider=None`) até existir meio real de pagar.

## Decisão

1. **Módulo `Subscriptions` + contrato em `Shared`:** `IOrganizerSubscriptionLookup` (`IsEnabled`, `FreeActiveMatchLimit`, `IsEntitledAsync`, `GetEntitledUserIdsAsync`) é a única ponte para Matches, que não referencia o módulo.
2. **Porta `IBillingGateway`** (`CreateCheckoutAsync`, `CancelAtPeriodEndAsync`, `GetSubscriptionAsync`, `ParseWebhook`) com `NullBillingGateway` (`None`, padrão) e `FakeBillingGateway` (`Fake`, só em Development, estado em memória). Guarda de inicialização fail-closed: provedor desconhecido, `Stripe` (sem adaptador), `Fake` fora de Development ou provedor ligado sem `Billing:WebhookSecret` impedem o host de subir.
3. **Estado local espelhado:** `OrganizerSubscriptions` (único por usuário e por id de assinatura do gateway) e `BillingWebhookEvents` (PK = id do evento). Sem dados de cartão; ids do gateway nunca saem na API. Migration aditiva `AddOrganizerSubscriptions`.
4. **Webhook seguro e idempotente:** controller anônimo próprio; corpo bruto ≤ 64 KB; HMAC-SHA256 sobre `"<t>.<corpo>"` com tolerância de 5 min e comparação em tempo constante; limite por IP. Após assinatura válida o estado vem de `GetSubscriptionAsync` (o corpo não é confiado) e o usuário só do que o servidor gravou no checkout. O registro do evento entra na **mesma** transação do estado; violação da PK concorrente → 200. O fake passa pelo mesmo caminho (endpoint de desenvolvimento gera evento assinado e chama o mesmo handler).
5. **Direito por prazo:** `Status != Ended` e (`CancelAtPeriodEnd` ? `agora < fim do período` : `agora < fim do período + carência`), carência `Billing:GraceDays` (padrão 3). Expira mesmo sem webhook ou job; o job `reconcile-subscriptions` (de hora em hora) só traz o estado real de volta.
6. **Limite sob trava:** `CreateMatchUseCase` conta partidas ativas (≥ 1 ocorrência futura não cancelada; série = 1) dentro de transação com `pg_advisory_xact_lock(classid, hash do organizador)`, após a geocodificação, e responde `409 match-limit-reached`. Só com a cobrança ligada e sem direito ao benefício.
7. **Destaque:** a listagem recebe os usuários com direito e prepende `OrderByDescending(destacado)` a cada ordenação, só quando a lista não é vazia; `totalCount` não muda; `isFeatured` por item.
8. **Aviso de falha de pagamento:** notificação `SubscriptionPaymentFailed` (feed e push, sem e-mail), deduplicada por assinatura + fim de período (vale para webhook e job).

## Alternativas consideradas

- **Stripe direto agora:** exigiria chave e rede indisponíveis aqui e acoplaria o domínio ao provedor; a porta permite trocar depois.
- **Confiar no corpo do webhook:** mais simples, mas um evento forjado/reordenado definiria o estado; consultar o gateway é a fonte da verdade.
- **Direito só por status do gateway (sem prazo):** um webhook perdido manteria benefício para sempre; o prazo limita o dano.
- **Contagem do limite sem trava:** duas criações simultâneas passariam do limite.
- **Destaque como filtro/ordenação própria:** quebraria a escolha de ordenação do usuário.
- **Dedupe do aviso pelo id do evento:** o job não tem evento; a chave por assinatura + período cobre os dois caminhos.

## Consequências

- Sem o adaptador do Stripe a funcionalidade não é ligada em produção: o §10 da spec (checkout real em sandbox) fica pendente para a spec seguinte; a tela do E2E usa o checkout simulado.
- Reativar um cancelamento pendente não existe (checkout com direito em vigor → `409 already-subscribed`); fica como evolução.
- Todas as ocorrências de uma série de assinante ficam em destaque.
- Rollback: reverter o código e manter as tabelas; aplicar a migration em produção antes do deploy. Preço real e valor de `Billing:PlanPriceLabel` ficam a definir.
