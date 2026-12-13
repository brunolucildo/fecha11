# Plano — Assinatura do organizador (partidas ilimitadas e destaque)

- **Status:** concluído (PR #40 mesclado em 2026-12-13; Advisor validou; P1 confirmada por Bruno; ajustes A2–A13 prevalecem sobre D1–D11)
- **Spec:** `.specs/0029-organizer-subscription-plans.md`
- **Branch:** `feat/0029-organizer-subscription-plans`
- **ADR:** 0033 (aceito por Bruno Silva em 2026-12-13)

## Contexto

Pela primeira vez há um limite de partidas ativas para quem não assina (R1) e um benefício de destaque na busca (R4). A cobrança recorrente é do gateway (Stripe Billing na spec); o Fecha11 guarda só o estado da assinatura. Esta sessão **não tem credenciais do Stripe nem acesso à rede** para ele.

## Decisões de Bruno (quiz de 2026-12-13)

1. **Gateway:** porta `IBillingGateway` + **fake** para teste e desenvolvimento; o adaptador real do Stripe fica para uma spec seguinte (quando houver chave, rede e ADR da dependência). Nenhuma cobrança real nesta entrega.
2. **Limite de não assinantes:** **3** partidas ativas (`Match` com ao menos uma ocorrência futura não cancelada; uma série conta 1); só barra **novas criações**.
3. **Preço:** **configurável**, sem valor no código (`Billing:PlanPriceLabel`, ex. "R$ …/mês", exibido na tela; o valor real vive no gateway).
4. **Destaque:** assinante vem **primeiro dentro da ordenação escolhida** (a ordenação do usuário vale entre os destacados e entre os demais), com selo "Destaque" no cartão.

5. **P1 confirmada (2026-12-13):** a assinatura fica **desligada em produção** (`Provider = None`) até existir um meio real de pagar; limite, destaque e tela só valem com o provedor ligado. A evidência de "checkout sandbox real" do §10 da spec **não é cumprida nesta entrega** (adaptador Stripe = spec seguinte).
6. **Padrões aceitos:** todas as ocorrências de uma série de assinante ficam destacadas; "assinar de novo" com direito vigente → `409 already-subscribed` (reativar cancelamento pendente = evolução).

## Premissas (P1 confirmada; as demais reversíveis, Bruno confirma)

- **P1 Chave de lançamento (confirmada):** a assinatura só existe quando há provedor configurado (`Billing:Provider` = `Fake` em desenvolvimento/testes; em produção o padrão é `None`). Com `None` o **limite não é aplicado**, o destaque não existe e a tela de assinatura fica oculta (`GET /me/subscription` → `enabled:false`; checkout → `503 billing-unavailable`). Motivo: publicar esta spec sem o adaptador real prenderia todo organizador em 3 partidas sem caminho de pagamento.
- **P2 Fake nunca em produção:** o provedor `Fake` só roda em Development (não existe ambiente "Testing": os testes usam `UseEnvironment("Development")`); com `Provider` desconhecido ou `Stripe` (não implementado) ou sem o segredo do webhook com provedor ligado, a aplicação falha na inicialização (padrão do Resend).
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

- **A1 (produto):** P1 confirmada por Bruno; a entrega é parcial por decisão dele (spec §11/§12 registram).
- **A2 Webhook:** controller próprio `[AllowAnonymous]` (os demais têm `Authorize(EmailVerified)` na classe); lê o corpo bruto antes de desserializar, com limite de tamanho; HMAC-SHA256 sobre `timestamp.body` com tolerância de ~5 min contra replay, comparado com `CryptographicOperations.FixedTimeEquals`; rate limit por IP; **nunca** registra o corpo em log.
- **A3 Respostas:** assinatura inválida → `400`; evento válido de tipo desconhecido → `200` sem efeito (com `400` o gateway reenvia e desativa o endpoint); `EventId` duplicado → `200`; a linha de `BillingWebhookEvents` entra na **mesma transação** da mudança de estado e a violação de unicidade vira `200`.
- **A4 Estado vindo do gateway:** a cada evento válido, o handler chama `GetSubscriptionAsync` e aplica o estado do gateway (não confia no corpo do evento); `UserId` só de metadata/`client_reference_id` definidos pelo servidor no checkout; índice único também em `GatewaySubscriptionId`. Sem `LastEventAt`.
- **A5 Fake pelo mesmo caminho:** o fake **não grava estado direto**; `POST /api/v1/dev/billing/complete-checkout`, mapeado só em `IsDevelopment()` (como `dev/last-email`), gera um evento assinado e o envia ao mesmo handler do webhook. O fake mantém estado em memória para `GetSubscriptionAsync`.
- **A6 Guarda:** ver P2.
- **A7 Regressão:** padrão `Provider = None` em `appsettings`/fábricas de teste; ligado por `UseSetting` só nos testes de assinatura e de limite (senão o limite quebra todo teste que cria mais de 3 partidas por organizador); revisar os seeds do E2E.
- **A8 Entitlement com prazo:** sempre `now < CurrentPeriodEnd + carência` (`Billing:GraceDays`, padrão 3), inclusive `PastDue` e `Active` sem cancelamento (se webhook e job falharem, o direito expira). O job de reconciliação só roda com `StartServer`, então é testado chamando o job direto.
- **A9 Trava do limite:** `pg_advisory_xact_lock(classid, objid)` com chave de namespace do módulo e hash estável do Guid; sequência `BeginTransactionAsync` → trava → contagem → `SaveChanges` → `Commit` (padrão de `CancelMatchUseCase`); "futura" = `StartsAt > now`, como na listagem.
- **A10 Destaque:** conjunto de assinantes como `List<Guid>` (`= ANY(@ids)`); `TotalCount` independe da ordenação; lista vazia não acrescenta o `OrderByDescending` (SQL atual intacto); `IsFeatured` como último parâmetro opcional de `MatchListItem`/`MatchListItemResponse`.
- **A11 Notificação:** `SubscriptionPaymentFailed` em `NotificationTypes` e `NoEmailTypes`, `DedupeKey` = id do evento; texto e link `/assinatura` no resolver/renderers.
- **A12 Fatias:** 1 vira 1a (back: estado, webhook, API, contrato `IOrganizerSubscriptionLookup`) e 1b (job, notificação, tela); checkout com direito vigente → `409 already-subscribed`.
- **A13 Padrões de produto:** série de assinante destaca todas as ocorrências; reativar antes do fim do período = `409` (aceitos por Bruno).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1a | Módulo `Subscriptions` (back): tabelas e migration, porta `IBillingGateway` + fake em memória, guarda de provedor, `GET/POST /me/subscription*`, webhook seguro e idempotente, endpoint dev de checkout, entitlement com carência, contrato `IOrganizerSubscriptionLookup` | R3, R5, R6 | integração (assinar pelo fluxo dev, `already-subscribed`, cancelar mantém até o fim do período e depois expira, webhook: assinatura inválida/replay/duplicado/desconhecido/estado do gateway, carência do entitlement, `enabled:false` sem provedor, guarda de inicialização) | concluída — `dotnet test --filter Subscriptions` 16/16; `dotnet format --verify-no-changes` ok (migration `AddOrganizerSubscriptions`; checkout simulado fica para a tela da 1b) |
| 1b | Job de reconciliação, notificação `SubscriptionPaymentFailed` (R6), tela `/assinatura` e link no perfil | R5, R6 | integração (job chamado direto, aviso sem e-mail) + Vitest da tela | concluída — back: Subscriptions+Notification* 207/207; front: Vitest subscription+proxy 15/15, eslint e tsc limpos (dedupe do aviso por assinatura+fim de período, em vez do id do evento) |
| 2 | Limite de partidas (R1/R2): contagem por `Match`, trava consultiva, `409 match-limit-reached`, aviso e link na criação de partida | R1, R2 | integração (3 ok/4ª recusada, série conta 1, assinante sem limite, cancelada libera vaga, expiração volta o limite, concorrência, provedor desligado = sem limite) + Vitest | concluída — MatchLimitTests 5/5 (inclui concorrência com trava advisory); Vitest criar-partida 13/13; eslint e tsc limpos |
| 3 | Destaque (R4/R7): `IOrganizerSubscriptionLookup` na listagem, ordenação com assinante primeiro, `isFeatured`, selo "Destaque" | R4, R7 | integração (ordem por cada `sortBy`, não assinante não destaca, assinatura expirada não destaca, formato do item) + Vitest do cartão | concluída — FeaturedListingTests 1/1 (todas as ordenações, contagem intacta, cobrança desligada igual); listagem existente 47/49 (2 falhas pré-existentes do banco local); Vitest match-card 9/9; eslint e tsc limpos |
| 4 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `INFRASTRUCTURE`, `ARCHITECTURE`, `TESTING`, `QA`) + ADR 0033 + gates finais | todos | E2E | concluída — E2E `organizer-subscription` 5/5; docs e ADR 0033 (aceito); gates finais abaixo |

## Riscos e rollback

- **Lançar o limite sem caminho de pagamento:** mitigado pela chave P1 (limite só com provedor ligado).
- **Fake em produção daria assinatura grátis:** mitigado por P2.
- **Webhook falso:** autenticado por assinatura; sem ela nada muda.
- **Concorrência na criação:** trava consultiva por organizador.
- Migration aditiva; rollback: reverter o código (o `Down` apaga as tabelas e perde o estado de assinatura).
- Aplicar a migration em produção antes do deploy.

## Gates finais

| Gate | Resultado |
|---|---|
| `dotnet test Fecha11.slnx` | 1268 passaram, 3 falharam: `MatchListingTests.Item_has_all_card_fields_with_expected_values`, `MatchListingTests.Free_match_card_has_null_pricePerParticipant` (pré-existentes, banco local com muitas ocorrências futuras) e `MatchDiscoveryFiltersTests.Distance_sort_without_location_falls_back_to_soon` (depende de o dia +16 estar vazio no banco local; as execuções de E2E deixaram outras partidas nele; mesma classe de dado sujo, não relacionada à 0029) |
| `dotnet test --filter Subscriptions` | `SubscriptionTests` 16 + job 1, `MatchLimitTests` 5, `FeaturedListingTests` 1: todos verdes |
| `dotnet format Fecha11.slnx --verify-no-changes` | ok |
| `npm run lint` / `npx tsc --noEmit` | limpos |
| `npx vitest run` | 876/876 |
| `npm run build` | ok |
| E2E `organizer-subscription` (Playwright) | 5/5 isolado e na suíte |
| E2E suíte completa (1 worker) | 99 passaram, 7 falharam (+ não executados em cadeia): 6 por "link de verificação inválido ou expirou" na confirmação de e-mail pela UI e 1 de card fora da primeira página. **A `main` limpa, no mesmo ambiente, também falha**: 97 passaram, 5 falharam (mesmos sintomas). São instabilidades pré-existentes do ambiente, cada spec passa isolado (ex.: `register.spec` 9/9). |

**Achado de regressão (A7) tratado:** vários specs de E2E semeiam mais de 3 partidas por organizador; por isso a API do E2E roda com `Billing__FreeActiveMatchLimit=50` (`playwright.config.ts`) e o spec da assinatura testa o limite com 50 e cancela as partidas ao final.

**Fora desta entrega (§10 da spec):** o checkout real em sandbox do gateway não foi feito (adaptador Stripe na spec seguinte); a funcionalidade fica desligada em produção (`Billing:Provider=None`).
