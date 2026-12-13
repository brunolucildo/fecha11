# Plano — Assinatura do organizador (partidas ilimitadas e destaque)

- **Status:** rascunho (aguarda validação do Advisor)
- **Spec:** `.specs/0029-organizer-subscription-plans.md`
- **Branch:** `feat/0029-organizer-subscription-plans`
- **ADR:** 0033 (proposto, na fatia 4)

## Contexto

Pela primeira vez há um limite de partidas ativas para quem não assina (R1) e um benefício de destaque na busca (R4). A cobrança recorrente é do gateway (Stripe Billing na spec); o Fecha11 guarda só o estado da assinatura. Esta sessão **não tem credenciais do Stripe nem acesso à rede** para ele.

## Decisões de Bruno (quiz de 2026-12-13)

1. **Gateway:** porta `IBillingGateway` + **fake** para teste e desenvolvimento; o adaptador real do Stripe fica para uma spec seguinte (quando houver chave, rede e ADR da dependência). Nenhuma cobrança real nesta entrega.
2. **Limite de não assinantes:** **3** partidas ativas (`Match` com ao menos uma ocorrência futura não cancelada; uma série conta 1); só barra **novas criações**.
3. **Preço:** **configurável**, sem valor no código (`Billing:PlanPriceLabel`, ex. "R$ …/mês", exibido na tela; o valor real vive no gateway).
4. **Destaque:** assinante vem **primeiro dentro da ordenação escolhida** (a ordenação do usuário vale entre os destacados e entre os demais), com selo "Destaque" no cartão.

## Premissas não confirmadas (reversíveis; Bruno confirma)

- **P1 Chave de lançamento:** a assinatura só existe quando há provedor configurado (`Billing:Provider` = `Fake` em desenvolvimento/testes; em produção o padrão é `None`). Com `None` o **limite não é aplicado**, o destaque não existe e a tela de assinatura fica oculta (`GET /me/subscription` → `enabled:false`; checkout → `503 billing-unavailable`). Motivo: publicar esta spec sem o adaptador real prenderia todo organizador em 3 partidas sem caminho de pagamento.
- **P2 Fake nunca em produção:** o provedor `Fake` é recusado fora de Development/Testing (falha na inicialização).
- **P3 Carência:** `PastDue` (cobrança recusada, gateway ainda tentando) mantém os benefícios; só o evento final do gateway os remove (R6).
- **P4 Aviso de falha (R6):** notificação no feed e push, sem e-mail.

## Requisitos

R1–R7 da spec.

## Decisões técnicas

- **D1 Módulo `Subscriptions`** (só referencia `Shared`), tabelas `OrganizerSubscriptions` (`UserId` único, `Status` Active|PastDue|Ended, `GatewayCustomerId`, `GatewaySubscriptionId`, `CurrentPeriodEnd`, `CancelAtPeriodEnd`, `LastEventAt`, `CreatedAt`, `UpdatedAt`) e `BillingWebhookEvents` (`EventId` único, idempotência). FK só no host: `UserId` → `AspNetUsers` `Restrict`. Migration aditiva `AddOrganizerSubscriptions`.
- **D2 Direito ao benefício (entitlement):** `Active` e (`!CancelAtPeriodEnd` ou `now < CurrentPeriodEnd`), ou `PastDue`. Calculado na leitura (não depende de job para expirar o cancelamento).
- **D3 Porta do gateway** (`IBillingGateway`): `CreateCheckoutAsync(userId, …) → url`, `CancelAtPeriodEndAsync(gatewaySubscriptionId)`, `GetSubscriptionAsync(gatewaySubscriptionId)` (reconciliação), `ParseWebhook(body, signature) → BillingEvent?`. O **fake** ativa na hora (período de 30 dias), aceita webhook assinado com segredo de configuração e é recusado em produção (P2).
- **D4 Webhook** `POST /api/v1/billing/webhook` (anônimo, autenticado só pela assinatura do gateway): idempotente por `EventId`; aplica o estado absoluto do evento só se mais novo que `LastEventAt`; evento desconhecido/assinatura inválida → `400` sem efeito.
- **D5 Reconciliação:** job recorrente (Hangfire) diário que, para assinaturas `Active`/`PastDue`, consulta o gateway e aplica o estado real (não confia só no webhook).
- **D6 Contratos em `Shared`:** `IOrganizerSubscriptionLookup` (`IsEntitledAsync(userId)` e `GetEntitledUserIdsAsync()` para o destaque), implementado por Subscriptions; Matches o consome.
- **D7 Limite (R1/R2):** em `CreateMatchUseCase`, depois da geocodificação e **sob trava consultiva por organizador** (`pg_advisory_xact_lock`) numa transação: conta as partidas ativas do organizador (Match ativo com ocorrência ativa futura); se `≥ 3` e sem direito ao benefício → `409 match-limit-reached` (com oferta de assinatura); senão grava. Só se aplica quando o provedor está ligado (P1).
- **D8 Destaque (R4/R7):** `ListMatchesUseCase` obtém o conjunto de assinantes com direito e antepõe `OrderByDescending(featured)` a **toda** ordenação; o item ganha `isFeatured`. Limite conhecido: o conjunto é carregado por consulta (cresce com o nº de assinantes; evolução = denormalizar na partida).
- **D9 Falha de cobrança (R6):** evento final do gateway → `Ended` sem apagar dado; `INotificationPublisher` publica `SubscriptionPaymentFailed` (feed/push, sem e-mail) na mesma transação.
- **D10 API:** `GET /api/v1/me/subscription` (`{ enabled, status, entitled, cancelAtPeriodEnd, currentPeriodEnd, freeMatchLimit, planPriceLabel }`; nunca ids do gateway), `POST /api/v1/me/subscription/checkout` (`{ checkoutUrl }`), `POST /api/v1/me/subscription/cancel` (idempotente; mantém até o fim do período), com rate limit próprio. Os dois `POST` exigem e-mail verificado.
- **D11 Front:** `/assinatura` (status, preço configurável, assinar → redireciona ao checkout, cancelar com confirmação), link "Assinatura" no perfil (só `enabled`), aviso de limite com link na criação de partida, selo "Destaque" no cartão.

## Ajustes do Advisor

(preenchido após a validação)

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Subscriptions`: tabelas e migration, porta `IBillingGateway` + fake, `GET/POST /me/subscription*`, webhook idempotente, entitlement, job de reconciliação, aviso de falha; tela `/assinatura` + link no perfil | R3, R5, R6 | integração (assinar, cancelar mantém até o fim do período e depois expira, webhook idempotente/fora de ordem/assinatura inválida, falha de cobrança, reconciliação, `enabled:false` sem provedor) + Vitest da tela | pendente |
| 2 | Limite de partidas (R1/R2): contagem por `Match`, trava consultiva, `409 match-limit-reached`, aviso e link na criação de partida | R1, R2 | integração (3 ok/4ª recusada, série conta 1, assinante sem limite, cancelada libera vaga, expiração volta o limite, concorrência, provedor desligado = sem limite) + Vitest | pendente |
| 3 | Destaque (R4/R7): `IOrganizerSubscriptionLookup` na listagem, ordenação com assinante primeiro, `isFeatured`, selo "Destaque" | R4, R7 | integração (ordem por cada `sortBy`, não assinante não destaca, assinatura expirada não destaca, formato do item) + Vitest do cartão | pendente |
| 4 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `INFRASTRUCTURE`, `ARCHITECTURE`, `TESTING`, `QA`) + ADR 0033 + gates finais | todos | E2E | pendente |

## Riscos e rollback

- **Lançar o limite sem caminho de pagamento:** mitigado pela chave P1 (limite só com provedor ligado).
- **Fake em produção daria assinatura grátis:** mitigado por P2.
- **Webhook falso:** autenticado por assinatura; sem ela nada muda.
- **Concorrência na criação:** trava consultiva por organizador.
- Migration aditiva; rollback: reverter o código (o `Down` apaga as tabelas e perde o estado de assinatura).
- Aplicar a migration em produção antes do deploy.

## Gates finais

(a preencher)
