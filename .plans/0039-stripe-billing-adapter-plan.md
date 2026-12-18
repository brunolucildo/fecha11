# Plano — Adaptador Stripe para a assinatura do organizador

- **Status:** pronto para implementar
- **Slug:** stripe-billing-adapter
- **Spec:** `.specs/0039-stripe-billing-adapter.md`
- **Data:** 2026-12-18

## Contexto

A `0029` entregou a assinatura com a porta `IBillingGateway`, `NullBillingGateway`, `FakeBillingGateway`, webhook assinado e idempotente, job `reconcile-subscriptions` e direito por prazo. `Billing:Provider=Stripe` hoje derruba a subida; o controller do webhook lê só `X-Billing-Signature`; a tela `/assinatura` carrega o estado uma vez. Falta o adaptador real.

## Objetivo

`Billing:Provider=Stripe` sobe com configuração válida e a assinatura funciona ponta a ponta em sandbox do Stripe, sem mudar as regras da `0029`.

## Não-objetivos

Portal do cliente, `Stripe.net`, pagamento de partida, Pix/boleto, cupons, trial, reembolso, nota fiscal e ligar o Stripe em produção.

## Usuários e permissões

Organizador autenticado com e-mail verificado (como hoje). O webhook é anônimo, protegido só pela assinatura do Stripe e pelo limite por IP já existente.

## Fluxos e estados

Ver a spec, seção 5. Estados novos: nenhum; a falha do Stripe passa a ter `BillingGatewayException` (checkout/cancelamento `503`; webhook `5xx`; job registra e segue).

## Requisitos

R1–R12 da spec `0039`.

## Contratos de dados

Sem migration e sem mudança de contrato público. Campos novos só em configuração: `STRIPE_SECRET_KEY` (segredo), `Billing:StripePriceId`, `Billing:StripeApiVersion` (padrão fixo no código, sobrescrevível), `Billing:WebhookSecret` (`whsec_…`, já existe). PII enviada ao Stripe: só o GUID do usuário e o id do preço.

## Integrações

- **Stripe REST** (`https://api.stripe.com`): `POST /v1/checkout/sessions`, `GET /v1/subscriptions/{id}`, `POST /v1/subscriptions/{id}` (`cancel_at_period_end`). `Authorization: Bearer`, `Stripe-Version` fixo, timeout 10 s, `Idempotency-Key` nos POST, sem retry automático em POST; `GET` sem retry (o job e o webhook já reconciliam).
- **Webhook:** cabeçalho `Stripe-Signature` (`t=…,v1=…[,v1=…]`), HMAC-SHA256 com o `whsec_…` como string UTF-8.
- **Falha:** timeout/rede/5xx/`429` → `BillingGatewayException`; `404` em `GET` → `null`.

## Decisões e premissas

- Decisão (Bruno, 2026-12-18): `HttpClient` direto; R$ 19,90/mês em cartão; sem portal do cliente; conta Stripe ainda a criar.
- Premissa: versão da API do Stripe fixada na implementação e registrada no ADR 0040.
- Premissa: não enviar e-mail ao Stripe.
- Dúvida em aberto: quando ligar em produção (decisão de Bruno, depois do R9).

## Abordagem

1. `BillingOptions`: `StripePriceId`, `StripeSecretKey`, `StripeApiVersion`; guard fail-closed em `Program.cs` (R1) trocando a recusa atual de `Stripe`.
2. `WebhookSignature.Verify` aceitando vários `v1` (testes de regressão do formato existente).
3. `BillingGatewayException` e o tratamento nos use cases, controller do webhook e job (R7).
4. `StripeBillingGateway` + `HttpClient` tipado registrado em `SubscriptionsModuleExtensions` quando `Provider=Stripe`.
5. Mapeamento de eventos e estados (R4, R5) com JSON de exemplo.
6. Docs, ADR 0040 e roteiro de sandbox (R9, R10).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
| - | ----- | ---------- | ------ | ------ |
| 1 | Configuração e guard fail-closed (`BillingOptions`, `Program.cs`) + `BillingGatewayException` e seu tratamento (checkout/cancelamento `503`, webhook `5xx`, job registra e segue) | R1, R7 | xUnit: subida falha sem cada variável, com chave `live` em Development e com prefixo inválido; checkout/cancelamento `503` e webhook `5xx` com gateway que lança; job continua | pendente |
| 2 | Webhook: `Verify` com vários `v1` e tradução de eventos Stripe → `BillingEvent` | R3, R4, R8 | xUnit: assinatura válida/expirada/adulterada, vários `v1`, cada tipo de evento, tipo desconhecido, usuário só de `client_reference_id` | pendente |
| 3 | `StripeBillingGateway`: checkout, cancelar e consultar estado | R2, R5, R6, R7, R8 | xUnit com `HttpMessageHandler` falso: corpo e cabeçalhos do checkout (sem e-mail), idempotência, URL só `checkout.stripe.com`, mapeamento de cada status, `404` → `null`, timeout/5xx/`429` → exceção, nenhum segredo em log | pendente |
| 4 | Registro por `Provider=Stripe`, cabeçalho do webhook por provedor, texto do preço e regressão com `Fake`/`None` | R3, R11 | xUnit de seleção de provedor; `npm run lint` e Playwright de assinatura com `Fake` | pendente |
| 5 | Front: estado de retorno do checkout em `/assinatura` (`?checkout=sucesso`/`cancelado`, reconsulta a cada 3 s por 30 s) | R12 | Vitest com relógio falso (confirmando → ativa; tempo esgotado; cancelado; sem parâmetro) e Playwright com `page.route` simulando a 3ª consulta ativa | pendente |
| 6 | Documentação e ADR 0040; roteiro de sandbox no `QA.md` | R9, R10 | `prettier` nos `.md` tocados; revisão de links | pendente |

## Arquivos previstos

- `src/Modules/Subscriptions/Application/BillingOptions.cs`, `WebhookSignature.cs`, `StripeBillingGateway.cs` (novo), `BillingGatewayException.cs` (novo), `SubscriptionUseCases.cs`, `ReconcileSubscriptionsJob.cs`
- `src/Modules/Subscriptions/Presentation/SubscriptionsModuleExtensions.cs`, `Controllers/BillingWebhookController.cs`
- `src/Api/Program.cs` — guard de inicialização
- `src/Tests/Fecha11.Api.Tests/Subscriptions/` — testes novos
- `web/app/assinatura/subscription-view.tsx` e `web/tests/` — retorno do checkout (R12); `web/e2e/organizer-subscription.spec.ts`
- `.adrs/0040-adaptador-stripe-por-httpclient.md`, `.adrs/README.md`
- `.docs/INFRASTRUCTURE.md`, `INTEGRATIONS.md`, `SECURITY.md`, `QA.md`, `TESTING.md`

## Testes

- Unitário/integração: xUnit sem rede (handler falso); Postgres real onde já se usa.
- E2E: Playwright de assinatura existente, com `Billing__Provider=Fake` (regressão).
- Manual (Bruno, com a conta): roteiro R9 com `stripe listen` e cartões de teste.

## Riscos e rollback

- Risco: mudança de forma da API do Stripe → versão fixa + JSON de teste dessa versão.
- Risco: estado local errado cobrando gente real → sandbox antes, `None` segue padrão.
- Como reverter: `Billing__Provider=None` desliga tudo; reverter o PR não deixa estado órfão (sem migration).

## Critério de pronto

- [ ] R1–R8, R10, R11 e R12 com teste passando; R9 executado por Bruno e registrado.
- [ ] `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint` verdes (falhas pré-existentes documentadas).
- [ ] Playwright de assinatura verde com `Fake`.
- [ ] ADR 0040 `proposto` e docs atualizados.
- [ ] Nenhum segredo em log, resposta ou repositório.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
| -------- | ------- | ----------- | ----------- |
| Conta Stripe, produto, preço de R$ 19,90/mês e chaves de teste | Sem isso R9 não roda | Não para o código; sim para R9 | Bruno |
| Virar `Billing__Provider=Stripe` em produção | Cobra pessoas reais | Sim, para a virada | Bruno |
