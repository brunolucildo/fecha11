# Plano — Adaptador Stripe para a assinatura do organizador

- **Status:** implementado; R9 pendente (evidência em sandbox) (2026-12-18). Fatias 1–5 entregues; R9 (evidência em sandbox) pendente manual, aguarda a conta Stripe de Bruno (Advisor: APROVADO COM AJUSTES A1–A15, incorporados)
- **Slug:** stripe-billing-adapter
- **Spec:** `.specs/0039-stripe-billing-adapter.md`
- **Data:** 2026-12-18

## Contexto

A `0029` entregou a assinatura com a porta `IBillingGateway`, `NullBillingGateway`, `FakeBillingGateway`, webhook assinado e idempotente, job `reconcile-subscriptions` e direito por prazo. `Billing:Provider=Stripe` hoje derruba a subida; o controller do webhook lê só `X-Billing-Signature`; a tela `/assinatura` carrega o estado uma vez.

## Objetivo

`Billing:Provider=Stripe` sobe com configuração válida e a assinatura funciona ponta a ponta em sandbox do Stripe, sem mudar as regras da `0029`.

## Não-objetivos

Portal do cliente, `Stripe.net`, pagamento de partida, Pix/boleto, cupons, trial, reembolso, nota fiscal e ligar o Stripe em produção.

## Usuários e permissões

Organizador autenticado com e-mail verificado (como hoje). O webhook é anônimo, protegido só pela assinatura do Stripe e pelo limite por IP já existente.

## Fluxos e estados

Ver a spec, seção 5. Novo: `BillingGatewayException` (checkout e cancelamento respondem `503`; webhook responde `503` sem registrar o evento; o job registra a falha sem ids e segue para a próxima assinatura).

## Requisitos

R1–R12 da spec `0039`.

## Contratos de dados

Sem migration e sem mudança de contrato público. Campos novos só em configuração: `STRIPE_SECRET_KEY` (segredo; **não** entra em `BillingOptions`, que é singleton: vai só para a configuração do `HttpClient`, como o Resend), `Billing:StripePriceId` e `Billing:WebhookSecret` (`whsec_…`, já existe). A versão da API do Stripe é uma **constante** no código, atrelada ao parser (sem configuração). O host passa ao adaptador o `FRONTEND_URL` já normalizado (o mesmo de `NotificationEmailOptions`); o módulo não lê outro módulo. PII enviada ao Stripe: só o GUID do usuário e o id do preço.

## Integrações

- **Stripe REST** (base fixa `https://api.stripe.com/`): `POST /v1/checkout/sessions` (form-urlencoded: `mode=subscription`, `line_items[0][price]`, `line_items[0][quantity]=1`, `allowed_payment_method_types[0]=card`, `client_reference_id`, `subscription_data[metadata][user_id]`, `locale=pt-BR`, `success_url`, `cancel_url`), `GET /v1/subscriptions/{id}` e `POST /v1/subscriptions/{id}` (`cancel_at_period_end=true`). `Authorization: Bearer`, `Stripe-Version` constante, timeout de 10 s, `Idempotency-Key` = GUID novo por chamada lógica (nunca determinístico por usuário), sem retry em POST nem em GET (o job e o webhook já reconciliam).
- **Validações:** o id da assinatura vindo do corpo ou do banco é validado com `^sub_[A-Za-z0-9]+$` e escapado antes de entrar no caminho. A URL devolvida pelo checkout só é aceita se `https`, host **igual** a `checkout.stripe.com` e sem userinfo; essa validação fica no adaptador (no caso de uso quebraria o `Fake`, que devolve caminho relativo).
- **Logs:** o `HttpClient` é registrado no host (`src/Api/Infrastructure/StripeBillingRegistration.cs`) com `.RemoveAllLoggers()` (como `SupabaseImageStorageRegistration`), porque o log padrão do `IHttpClientFactory` grava a URI completa, com `sub_…`, em Information.
- **Erros do Stripe:** qualquer status não-2xx (exceto `404` em `GET`), timeout (`TaskCanceledException` só `when (!ct.IsCancellationRequested)`), rede, 5xx, `429` e JSON inesperado viram `BillingGatewayException` com mensagem genérica (o Hangfire grava mensagem e stack trace no banco). Só se registra o status HTTP e `error.type`/`error.code`, nunca `error.message`.
- **Eventos do webhook:** o formato vem da versão do **endpoint** do webhook (ou da conta), não do `Stripe-Version` das nossas chamadas. O parser de `invoice.payment_failed` lê `data.object.parent.subscription_details.subscription` e o legado `data.object.subscription`, e registra um aviso sem ids quando o `api_version` do evento difere da constante. `current_period_end` pode estar em `items.data[].current_period_end` nas versões novas: a versão exata é conferida na documentação do Stripe ao implementar e os JSON de teste saem dela (não inventar a versão).
- **Webhook:** `null` (→ `400`) só para assinatura inválida ou JSON ilegível. Evento válido sem assinatura de interesse (fatura avulsa, checkout em modo `payment`, `client_reference_id` que não é GUID) vira `BillingEvent` com ids nulos e responde `200`. `Verify` guarda todos os `v1`, compara cada um com `FixedTimeEquals`, ignora `v0` e mantém a tolerância de 5 min e o HMAC com o `whsec_…` inteiro como chave UTF-8.

## Decisões e premissas

- Decisão (Bruno, 2026-12-18): `HttpClient` direto; R$ 19,90/mês em cartão; sem portal do cliente; conta Stripe ainda a criar.
- Decisão (Bruno, 2026-12-18): a tela confirma o pagamento ao voltar do checkout (R12).
- Premissa: não enviar e-mail ao Stripe.
- Premissa (não confirmada): o job de reconciliação segue para a próxima assinatura quando uma falha.
- Premissa (não confirmada): assinatura em dobro por dois checkouts abertos antes do webhook é risco conhecido; o botão Assinar fica escondido durante "Confirmando".
- Dúvida em aberto: quando ligar em produção (decisão de Bruno, depois do R9).

## Abordagem

A ordem das fatias segue a independência de cada uma: até a fatia 3 o guard continua recusando `Stripe`, então a API nunca sobe com o provedor ligado e sem gateway registrado.

## Fatias de implementação

| #   | Fatia                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         | Requisitos                                 | Testes                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              | Status                                                                                                                                                                                                                                                                                                                                                                              |
| --- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 1   | `WebhookSignature` com vários `v1` (ignora `v0`; regressão do formato antigo) e `BillingGatewayException` com seu tratamento: casos de uso devolvem `Unavailable` (checkout e cancelamento `503`; no cancelamento, se o POST funcionou e o GET falhou, aplica `CancelAtPeriodEnd=true` local); webhook com novo outcome devolve `503` genérico sem registrar o evento; `ReconcileAsync` captura só `BillingGatewayException` por assinatura, salva as que deram certo e devolve a contagem de falhas (o job registra sem ids) | R3 (assinatura), R7                        | xUnit com decorator do `Fake` que lança (via `ConfigureTestServices`): checkout e cancelar `503`; webhook com falha `503` e sem `BillingWebhookEvent`, reenvio depois `200` com efeito; job com duas vencidas, uma lança e a outra é atualizada; `Verify` com dois `v1` (só o segundo válido) e com `v0`; formato antigo                                                                                                                                                                                                                                                                                                            | concluída (2026-12-18): `dotnet test --filter Subscriptions` 40 aprovados (17 novos); build sem erros; `dotnet format` falha só no `Program.cs` linhas 191–195, igual sem as mudanças (pré-existente local)                                                                                                                                                                         |
| 2   | `StripeBillingGateway` (em `Subscriptions/Infrastructure`) e parser de eventos: checkout (corpo form, URL validada, `Idempotency-Key` novo a cada chamada), cancelar, consultar estado, mapeamento de status e de eventos, validação do id `sub_…`                                                                                                                                                                                                                                                                            | R2, R4, R5, R6, R7 (lado do adaptador), R8 | xUnit com `HttpMessageHandler` falso: corpo sem e-mail nem nome; `allowed_payment_method_types[0]=card`; idempotência muda entre dois checkouts; URL de outro host, `http` ou com userinfo rejeitada; cada status; `404` vira `null`; 400/401/403/429/5xx/timeout/JSON inesperado viram exceção genérica; `Active` sem data de período lança; `Ended` sem data usa `ended_at`/`canceled_at`; eventos (cada tipo, `invoice.*` nos dois formatos, tipo desconhecido, fatura avulsa e `client_reference_id` inválido com ids nulos); JSON de exemplo menores que 64 KB                                                                 | concluída (2026-12-18): `dotnet test --filter Subscriptions` 147 aprovados (107 novos); build sem erros; `StripeApiVersion = 2026-12-16.endive` (docs.stripe.com/api/versioning); `current_period_end` em `items.data[]`; id em `invoice.*` em `parent.subscription_details.subscription` com fallback legado; timeout real de 10 s e aviso de `api_version` sem teste automatizado |
| 3   | Guard fail-closed, registro no host (`StripeBillingRegistration.cs`, `RemoveAllLoggers`), cabeçalho do webhook por provedor e texto do preço                                                                                                                                                                                                                                                                                                                                                                                  | R1, R3 (cabeçalho), R7 (log), R11          | xUnit de configuração com casos explícitos (o `InlineData("Stripe", …)` antigo vira caso de configuração válida): cada variável ausente, prefixos `sk_`/`rk_`/`price_`/`whsec_`, chave `live` em Development, mensagem sem os valores; integração no host com `Provider=Stripe` e handler primário falso: webhook em `Stripe-Signature` com dois `v1` grava a linha e concede o benefício; o mesmo corpo em `X-Billing-Signature` dá `400`; GET `503` dá webhook `503` sem evento gravado e o reenvio dá `200`; `ILoggerProvider` capturando logs sem `sk_`, `rk_`, `whsec_`, `sub_`, `cus_` e `cs_`; regressão com `Fake` e `None` | concluída (2026-12-18): `dotnet test --filter Subscriptions` 166 aprovados (19 novos de config e host); build sem erros; o `InlineData("Stripe", "segredo")` antigo foi removido (o provedor agora é válido; os casos de `Stripe` ficam em `StripeBillingConfigurationTests`); caso `sk_live_` aceito fora de Development sem teste automatizado                                    |
| 4   | Front: retorno do checkout em `/assinatura` (`?checkout=sucesso` ou `cancelado`; reconsulta a cada 3 s por 30 s enquanto `!entitled`; botão Assinar escondido em "Confirmando"; falha de uma consulta não interrompe; `<Suspense>` no `page.tsx`)                                                                                                                                                                                                                                                                             | R12                                        | Vitest com relógio falso (confirmando e depois ativa; tempo esgotado; cancelado; sem parâmetro; assinatura `ended` que assina de novo); `npm run lint`, `npm run test` e `npm run build`; Playwright com `page.route` devolvendo o `SubscriptionResponse` completo na 3ª consulta; o E2E atual do checkout simulado não muda                                                                                                                                                                                                                                                                                                        | concluída (2026-12-18): Vitest 18 aprovados (12 novos, relógio falso), lint e `tsc` sem erros, `npm run build` ok, Playwright 7 aprovados (2 novos + 5 existentes). Desvio: `searchParams` lido no servidor e passado por prop sob `<Suspense>` (e não `useSearchParams`, que quebraria o mock existente); sem `router.replace`, então um refresh refaz o ciclo de 30 s             |
| 5   | Documentação e ADR 0040: variáveis, fluxo de dados, `API.md` (cabeçalho por provedor), eventos a assinar e **versão do endpoint igual à constante**, configuração obrigatória do painel _Revenue recovery_ ("cancelar a assinatura quando as tentativas acabarem"; sem isso `unpaid` encerra sem aviso e `past_due` nunca expira), permissões do `rk_` (ajustar se vier `403`) e roteiro de sandbox no `QA.md` com status "pendente: aguarda a conta"                                                                         | R9 (roteiro), R10                          | `prettier` nos `.md` tocados; revisão de links                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      | concluída (2026-12-18): ADR 0040 `proposto` em `.adrs/0040-adaptador-stripe-por-httpclient.md` e índices atualizados; `API.md`, `QA.md` (roteiro R9 pendente), `INFRASTRUCTURE.md`, `INTEGRATIONS.md`, `SECURITY.md`, `OBSERVABILITY.md`, `ROADMAP.md`, `AGENTS.md` e `README.md` sincronizados; `prettier --check` ok (ver relatório)                                              |

## Arquivos previstos

- `src/Modules/Subscriptions/Application/`: `WebhookSignature.cs`, `SubscriptionUseCases.cs`, `ReconcileSubscriptionsJob.cs`, `BillingGatewayException.cs` (novo), `BillingOptions.cs` (só o que não é segredo)
- `src/Modules/Subscriptions/Infrastructure/StripeBillingGateway.cs` e `StripeEventParser.cs` (novos)
- `src/Modules/Subscriptions/Presentation/Controllers/BillingWebhookController.cs`
- `src/Api/Infrastructure/StripeBillingRegistration.cs` (novo) e `src/Api/Program.cs` (guard e registro, fatia 3)
- `src/Tests/Fecha11.Api.Tests/Subscriptions/` — testes novos e ajuste de `SubscriptionTests.cs`
- `web/app/assinatura/page.tsx`, `subscription-view.tsx`, `web/tests/` e `web/e2e/organizer-subscription.spec.ts` — retorno do checkout (R12)
- `.adrs/0040-adaptador-stripe-por-httpclient.md`, `.adrs/README.md`
- `.docs/INFRASTRUCTURE.md`, `INTEGRATIONS.md`, `SECURITY.md`, `QA.md`, `TESTING.md`, `API.md`

## Testes

- Unitário e integração: xUnit sem rede (handler falso); Postgres real onde já se usa.
- E2E: Playwright de assinatura existente, com `Billing__Provider=Fake` (regressão), mais o caso novo de retorno do checkout com consulta simulada.
- Manual (Bruno, com a conta): roteiro R9 com `stripe listen` e cartões de teste.

## Riscos e rollback

- Risco: mudança de forma da API do Stripe, ou do formato dos eventos do endpoint → versão constante, endpoint criado com a mesma versão e JSON de teste dessa versão.
- Risco: estado local errado cobrando gente real → sandbox antes; `None` segue padrão.
- Risco: vazamento de id ou segredo pelo log do `HttpClient` → `RemoveAllLoggers` e teste de captura no host.
- Como reverter: `Billing__Provider=None` desliga tudo; reverter o PR não deixa estado órfão (sem migration).

## Critério de pronto

- [x] R1–R8, R10, R11 e R12 com teste passando; R9: roteiro entregue no `QA.md` como **pendente manual** (aguarda a conta Stripe); o pronto desta execução não depende de R9.
- [x] `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint`, `npm run test` e `npm run build` verdes (falhas pré-existentes documentadas). Evidência por fatia na tabela acima; `dotnet format` falha só em `Program.cs` linhas 191–195, igual sem as mudanças (pré-existente local).
- [x] Playwright de assinatura verde com `Fake`.
- [x] ADR 0040 (aceito por Bruno Silva em 2026-12-18) e docs atualizados.
- [x] Nenhum segredo em log, resposta ou repositório.

## Perguntas abertas

| Pergunta                                                                                                                             | Impacto                                     | Bloqueante?                    | Quem decide |
| ------------------------------------------------------------------------------------------------------------------------------------ | ------------------------------------------- | ------------------------------ | ----------- |
| Conta Stripe, produto, preço de R$ 19,90/mês e chaves de teste                                                                       | Sem isso R9 não roda                        | Não para o código; sim para R9 | Bruno       |
| Virar `Billing__Provider=Stripe` em produção                                                                                         | Cobra pessoas reais                         | Sim, para a virada             | Bruno       |
| Test Clock só vale para cliente criado com `test_clock` e o checkout não envia `customer`: como provar renovação e falha em sandbox? | Muda o roteiro R9 (a spec cita Test Clock)  | Não para o código; sim para R9 | Bruno       |
| Dois checkouts abertos antes do webhook geram duas assinaturas cobradas (a linha do usuário reaproveita só uma)                      | Cobrança em dobro                           | Não                            | Bruno       |
| Job de reconciliação com o Stripe fora do ar: até ~33 min por execução (200 × 10 s); parar após N falhas seguidas?                   | Muda o texto do R7 ("segue para a próxima") | Não                            | Bruno       |
