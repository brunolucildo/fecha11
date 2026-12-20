# 0040 — Adaptador Stripe da assinatura do organizador: HttpClient direto, Checkout hospedado e versão da API fixa

- **Status:** aceito (Bruno Silva, 2026-12-18)
- **Data:** 2026-12-18

## Contexto

A spec `0029` entregou a assinatura do organizador com a porta `IBillingGateway` (ADR 0033) e dois provedores: `None` (padrão, funcionalidade desligada) e `Fake` (só em `Development`). `Billing:Provider=Stripe` derrubava a subida de propósito, porque não havia adaptador. A spec `0039-stripe-billing-adapter` fecha essa pendência. Decisões de Bruno (2026-12-18): chamar a API REST do Stripe por `HttpClient`, sem o pacote `Stripe.net`; plano único de **R$ 19,90 por mês**, cartão, BRL; **sem portal do cliente** do Stripe. A conta Stripe ainda não existe, então o código é testado sem rede e a evidência em sandbox (R9) espera a conta; ligar o Stripe em produção é decisão separada.

Forças: o Render free e o orçamento zero (ADR 0005) pedem poucas dependências; a porta já impõe que o estado venha sempre de `GetSubscriptionAsync` e o verificador de webhook já usa o formato `t=<unix>,v1=<hex>`; a API do Stripe muda de forma entre versões (ex.: `current_period_end` passou para `items.data[]` e o id da assinatura em `invoice.*` passou para `parent.subscription_details.subscription`).

## Decisão

1. **`StripeBillingGateway`** (`src/Modules/Subscriptions/Infrastructure/`) implementa `IBillingGateway` com `HttpClient` tipado para `https://api.stripe.com/`, timeout de 10 s por chamada e `Authorization: Bearer`. **Sem `Stripe.net`.** O parser de eventos (`StripeEventParser`) é separado e testado com JSON da versão fixa.
2. **Checkout hospedado pelo Stripe** (Checkout Session, `mode=subscription`, `allowed_payment_method_types[0]=card`, `locale=pt-BR`) com o preço configurado em `Billing:StripePriceId`. O único dado nosso enviado é o GUID do usuário (`client_reference_id` e `subscription_data[metadata][user_id]`) e o id do preço; o e-mail é coletado pelo próprio Stripe. A URL devolvida só é aceita se for `https`, host igual a `checkout.stripe.com` e sem userinfo. O texto do preço vem de `Billing:PlanPriceLabel`; o valor real vive no Stripe.
3. **Sem portal do cliente.** Cancelar é `cancel_at_period_end=true` pela nossa tela.
4. **Versão da API fixa**, constante `StripeBillingGateway.StripeApiVersion = "2026-12-16.endive"`, enviada em `Stripe-Version` e atrelada ao parser. O endpoint do webhook no painel deve ser criado **com a mesma versão** (o formato dos eventos vem da versão do endpoint, não do cabeçalho das nossas chamadas); o parser registra um aviso sem ids quando o `api_version` do evento difere. Trocar a versão exige novo JSON de teste e novo ADR ou emenda.
5. **Estado sempre relido do gateway.** O corpo do webhook só diz "algo mudou" e qual assinatura; o estado vem de `GET /v1/subscriptions/{id}`. O usuário vem só de `client_reference_id`, gravado por nós.
6. **Fail-closed no mapeamento de status:** `active`/`trialing` → `Active`; `past_due` → `PastDue`; qualquer outro valor (`canceled`, `unpaid`, `incomplete`, `incomplete_expired`, `paused` ou desconhecido) → `Ended`. Nunca se concede benefício sem pagamento confirmado.
7. **Fail-closed na configuração:** com `Billing:Provider=Stripe`, a API só sobe com `STRIPE_SECRET_KEY` (`sk_`/`rk_`), `Billing:StripePriceId` (`price_`) e `Billing:WebhookSecret` (`whsec_`); chave `live` é recusada em `Development`. As mensagens de erro não trazem valores.
8. **Chave fora de `BillingOptions`** (singleton injetado em vários pontos): `STRIPE_SECRET_KEY` vai só para o cabeçalho do `HttpClient`, registrado no host (`src/Api/Infrastructure/StripeBillingRegistration.cs`), como o Resend e o Supabase Storage.
9. **`RemoveAllLoggers()`** no `HttpClient`: o log padrão do `IHttpClientFactory` grava a URI completa (com `sub_…`) em `Information`.
10. **Falhas viram `BillingGatewayException`** com mensagem fixa (timeout, rede, 5xx, `429`, status não-2xx exceto `404` em `GET`, JSON inesperado), sem retry em `POST` nem em `GET`. Checkout e cancelamento respondem `503`; o webhook responde `503` sem registrar o evento (o Stripe reenvia); o job de reconciliação registra a falha sem ids e segue para a próxima assinatura. Chamadas `POST` levam `Idempotency-Key` com GUID novo por chamada lógica.
11. **Cabeçalho do webhook por provedor:** `Stripe-Signature` com `Stripe`, `X-Billing-Signature` nos demais. `WebhookSignature` aceita vários `v1` (rotação de segredo), ignora `v0` e mantém tolerância de 5 min e comparação em tempo constante.

## Alternativas consideradas

| Alternativa                             | Prós                                        | Contras                                                                         | Por que não                                                                                                                  |
| --------------------------------------- | ------------------------------------------- | ------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------- |
| Pacote `Stripe.net`                     | Tipos prontos, menos código nosso           | Dependência grande para 3 chamadas; versão da API acoplada à do pacote          | Decisão de Bruno; a superfície usada é pequena e fica mais fácil de auditar para vazamento                                   |
| Portal do cliente do Stripe             | Troca de cartão e faturas sem código nosso  | Mais uma superfície de produto e de configuração                                | Decisão de Bruno; fica como evolução se virar queixa                                                                         |
| Pix e boleto                            | Meios comuns no Brasil                      | Não atendem cobrança recorrente automática                                      | Fora do escopo; só cartão                                                                                                    |
| Test Clock do Stripe no roteiro         | Simula renovação e falha sem esperar um mês | Só vale para cliente criado com `test_clock`, e o checkout não envia `customer` | Mantido como pergunta aberta para o roteiro R9 (ver `QA.md`); alternativa: `stripe trigger` e cartão que recusa na renovação |
| Confiar no corpo do webhook             | Menos uma chamada                           | Evento forjado ou reordenado definiria o estado                                 | Já descartado no ADR 0033                                                                                                    |
| Versão da API configurável por variável | Troca sem deploy                            | Parser e JSON de teste deixam de corresponder à versão em uso                   | Constante no código, atrelada ao parser                                                                                      |

## Consequências

- Positivas: nenhuma dependência nova; a regra de negócio da `0029` não muda (o adaptador só alimenta a porta); `Billing:Provider=None` continua o padrão e desliga tudo; sem migration, então reverter o PR não deixa estado órfão.
- Negativas e limites conhecidos:
  - **Cartão recusado só se resolve cancelando e assinando de novo** (sem portal, não há como trocar o cartão); o aviso `SubscriptionPaymentFailed` já existe.
  - **Assinatura em dobro** é risco conhecido: dois checkouts abertos antes do webhook chegar geram duas assinaturas cobradas (a linha do usuário reaproveita só uma). A tela esconde o botão Assinar durante "Confirmando seu pagamento".
  - **Configuração obrigatória no painel do Stripe (Revenue recovery):** "cancelar a assinatura quando as tentativas acabarem". Sem isso, `unpaid` encerra sem aviso e `past_due` nunca expira.
  - Mais código nosso para manter (formato de eventos e campos que mudam entre versões do Stripe).
  - Com o Stripe fora do ar, o job de reconciliação pode levar até cerca de 33 min por execução (200 assinaturas × 10 s); limite de falhas seguidas não foi decidido.
- Impacto em operação: três variáveis novas (`STRIPE_SECRET_KEY`, `Billing__StripePriceId`, `Billing__WebhookSecret` com `whsec_`) e um endpoint de webhook a criar no painel com os quatro eventos (`checkout.session.completed`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.payment_failed`) e a versão `2026-12-16.endive`. **Virar `Billing__Provider=Stripe` em produção com chaves reais é decisão separada de Bruno**, depois da evidência em sandbox (R9).
- Referências: `.specs/0039-stripe-billing-adapter.md`, `.plans/0039-stripe-billing-adapter-plan.md`, ADR 0033.

## Riscos conhecidos e decisões pendentes

- **Versão de API fixa.** A versão fixa (`StripeApiVersion`) exige rever o formulário enviado ao Stripe a cada troca da constante: a `2026-12-16.endive` removeu `payment_method_types` do Checkout (o adaptador usa `allowed_payment_method_types`), e os testes com handler falso não pegam esse tipo de quebra.
- **`past_due` e o fim do direito.** O Stripe pode avançar `current_period_end` para o fim do novo período antes de cobrar. Assim, uma renovação com falha mantém o direito até o fim do período não pago, mais a carência, se o evento de cancelamento se perder ou o _Revenue recovery_ não estiver configurado. Mitigação possível, a decidir por Bruno: usar `current_period_start` como fim do direito em `past_due`. Isso não foi conferido em sandbox: validar no roteiro R9, passo 7, registrando o `currentPeriodEnd` devolvido em `PastDue`.
- **Tela de retorno após o timeout.** O botão Assinar segue escondido e o parâmetro `?checkout=sucesso` permanece na URL. Decisão de produto pendente.
- **Janela de reconsulta.** É de 10 × (3 s + latência), não um prazo absoluto de 30 s.
- **Checkout sobre assinatura ainda vigente.** Um checkout concluído sobre uma assinatura vigente sobrescreve a linha sem aviso, o que permite cobrança em dobro. Não há log operacional para isso hoje.
