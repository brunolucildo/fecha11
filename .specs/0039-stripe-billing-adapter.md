# 0039 — Adaptador Stripe para a assinatura do organizador

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** pronta
- **Slug:** stripe-billing-adapter
- **Data:** 2026-12-18
- **Atualizado em:** 2026-12-18
- **Owner:** Bruno Silva
- **Relacionados:** `.specs/0029-organizer-subscription-plans.md` (R1–R7 e §10); `.adrs/0033-assinatura-do-organizador-gateway-e-direito-por-prazo.md`; `.plans/0039-stripe-billing-adapter-plan.md`; `.docs/INTEGRATIONS.md`, `.docs/SECURITY.md`, `.docs/INFRASTRUCTURE.md`

## 1. Escopo

### Dentro do escopo

- Adaptador `StripeBillingGateway` para a porta `IBillingGateway` (`CreateCheckoutAsync`, `CancelAtPeriodEndAsync`, `GetSubscriptionAsync`, `ParseWebhook`), chamando a API REST do Stripe por `HttpClient` (sem o pacote `Stripe.net`).
- Checkout hospedado pelo Stripe (Checkout Session, modo assinatura, cartão), cancelamento no fim do período, consulta do estado e webhook assinado.
- Configuração e guarda de inicialização fail-closed para `Billing:Provider=Stripe` (hoje o host recusa subir com ele).
- Preço único de R$ 19,90 por mês, criado no painel do Stripe; o texto exibido vem de `Billing:PlanPriceLabel`.
- Evidência em sandbox do Stripe (chaves de teste) e atualização dos documentos.

### Fora do escopo

- Portal do cliente do Stripe (trocar cartão, ver faturas): **decisão de Bruno, 2026-12-18**. Limite conhecido: quem tiver o cartão recusado não consegue trocá-lo; só cancela e assina de novo.
- Pagamento de partida (spec `0028`/pagamento manual), outros gateways, Pix e boleto (não atendem cobrança recorrente), cupons, trial, reembolso, nota fiscal e impostos.
- Mudar qualquer regra de negócio da `0029` (limite de 3 partidas, destaque, carência, reconciliação): o adaptador só alimenta a porta.
- Virar a chave de produção (`Billing__Provider=Stripe` no Render com chaves reais): é decisão separada de Bruno depois da evidência em sandbox.

## 2. Contexto

A `0029` entregou a assinatura do organizador com uma porta de gateway e dois provedores: `None` (padrão, assinatura desligada) e `Fake` (só em `Development`). Em produção a funcionalidade fica desligada porque não há meio real de pagar; `Billing:Provider=Stripe` hoje derruba a subida de propósito (ADR 0033). A porta já foi desenhada para o Stripe: o verificador de webhook usa o formato `t=<unix>,v1=<hex>` (HMAC-SHA256 sobre `"<t>.<corpo>"`, tolerância de 5 min) e o estado é sempre relido do gateway (`GetSubscriptionAsync`), nunca confiado do corpo do evento.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                                |
| ------------------------ | -------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador que quer mais de 3 partidas ativas e destaque na busca; Bruno (receita)                      |
| Decisão ou ação que muda | O organizador passa a poder pagar de verdade; a assinatura deixa de ser só simulada                      |
| Resultado esperado       | `Billing:Provider=Stripe` funciona ponta a ponta em sandbox e fica pronto para ser ligado em produção    |
| Métrica de sucesso       | Roteiro de sandbox completo (assinar, webhook, cancelar, falha de pagamento) com o estado local correto  |

## 4. Requisitos

| ID  | Requisito                       | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                                                         |
| --- | ------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Configuração fail-closed        | Must       | Given `Billing:Provider=Stripe`, When faltar `STRIPE_SECRET_KEY`, `Billing:StripePriceId` ou `Billing:WebhookSecret` (que deve começar com `whsec_`), ou a chave não começar com `sk_`/`rk_`, Then a API não sobe, com mensagem sem valores. Em `Development`, chave `sk_live_`/`rk_live_` também impede a subida.                           |
| R2  | Checkout                        | Must       | Given um organizador sem assinatura em vigor, When pede o checkout, Then é criada uma Checkout Session (modo assinatura, o preço configurado, `client_reference_id` e `subscription_data.metadata.user_id` = id do usuário, idioma `pt-BR`, URLs de sucesso e cancelamento em `FRONTEND_URL/assinatura`) e a resposta traz só uma URL `https://checkout.stripe.com/…`. A chamada usa chave de idempotência. |
| R3  | Webhook assinado                | Must       | Given uma requisição ao webhook, When a assinatura `Stripe-Signature` for inválida, expirada (> 5 min) ou ausente, Then `ParseWebhook` devolve `null` (a API responde como hoje). Aceita vários `v1` no cabeçalho (rotação de segredo). Comparação em tempo constante.                                                                   |
| R4  | Tradução dos eventos            | Must       | Given um evento válido, Then `checkout.session.completed` → `checkout.completed` (usuário vindo só de `client_reference_id`, assinatura de `subscription`), `customer.subscription.updated` e `invoice.payment_failed` → `subscription.updated`, `customer.subscription.deleted` → `subscription.ended`; `EventId` = `evt_…`; qualquer outro tipo é aceito com `200` sem efeito. |
| R5  | Estado lido do Stripe           | Must       | Given o id de uma assinatura, When `GetSubscriptionAsync`, Then `active`/`trialing` → `Active`; `past_due`/`unpaid`/`incomplete` → `PastDue`; `canceled`/`incomplete_expired` → `Ended`; `CurrentPeriodEnd`, `CancelAtPeriodEnd` e `EndedByPaymentFailure` (cancelada com motivo `payment_failed`) corretos; `404` do Stripe → `null`.                         |
| R6  | Cancelar no fim do período      | Must       | Given uma assinatura ativa, When o organizador cancela, Then o adaptador envia `cancel_at_period_end=true` (com chave de idempotência); repetir a chamada não falha.                                                                                                                                                                       |
| R7  | Falha do Stripe não vaza        | Must       | Given timeout (10 s), rede ou resposta 5xx/`429` do Stripe, Then o adaptador lança uma `BillingGatewayException` própria (sem retry cego em POST); checkout e cancelamento respondem `503` (hoje uma exceção do gateway viraria `500`: o caminho `Unavailable` só cobre o provedor desligado); no webhook, falha ao reler o estado devolve `5xx` para o Stripe reenviar; no job de reconciliação, a falha é registrada (sem segredo) e o job segue para a próxima assinatura. Nenhum log, resposta ou exceção contém a chave, o segredo do webhook ou ids do Stripe na API pública.            |
| R8  | Dados mínimos ao Stripe         | Must       | Given o checkout, Then o único dado nosso enviado é o id opaco do usuário (GUID) e o id do preço; **não** se envia e-mail, nome, telefone nem dados da partida. O Stripe coleta o e-mail no próprio checkout.                                                                                                                              |
| R9  | Evidência em sandbox            | Must       | Given conta Stripe em modo teste e `stripe listen` encaminhando para `/api/v1/billing/webhook`, When se executa o roteiro (assinar com cartão `4242…`, ver a assinatura ativa e o benefício, cancelar e ver "ativa até o fim do período", falha de pagamento com cartão de teste que recusa na renovação), Then o estado local espelha cada etapa. Registrar no `QA.md`. |
| R10 | Documentação e ADR              | Must       | Given a entrega, Then existe ADR 0040 (`proposto`) com a decisão HttpClient × SDK e a versão fixa da API do Stripe, e `INFRASTRUCTURE.md`, `INTEGRATIONS.md`, `SECURITY.md` e `QA.md` descrevem variáveis, fluxo de dados, limite do portal e passos manuais.                                                                              |
| R11 | Texto do preço                  | Should     | Given `Billing:PlanPriceLabel` = "R$ 19,90/mês", Then `/assinatura` mostra esse texto; o valor real vive no Stripe e não está no código.                                                                                                                                                                                                  |

## 5. Fluxos e estados

- **Caminho feliz:** organizador abre `/assinatura` → "Assinar" → API cria a sessão → redireciona ao Stripe → paga → volta a `/assinatura` → o webhook `checkout.session.completed` chega, o servidor relê a assinatura no Stripe e grava o estado → benefícios na hora.
- **Vazio:** sem assinatura, a tela mostra o plano e o botão (como hoje).
- **Carregando:** botão desabilitado enquanto o checkout é criado; ao voltar do Stripe, a tela consulta o estado local (o webhook pode demorar alguns segundos; a tela mostra "processando" e reconsulta, como já faz com o fake).
- **Erro:** Stripe fora do ar ou timeout → mensagem de indisponibilidade, sem criar estado; webhook inválido → rejeitado sem efeito.
- **Sucesso parcial:** webhook perdido → o job `reconcile-subscriptions` (de hora em hora) relê o estado no Stripe; o direito por prazo (ADR 0033) limita o dano.
- **Cancelamento/retry:** cancelar agenda o fim no período pago; o Stripe reenvia webhooks com falha (a deduplicação por `evt_…` já existe).
- **Pagamento recusado:** o Stripe tenta de novo conforme as regras dele; ao esgotar, cancela por falha de pagamento → `Ended` com `EndedByPaymentFailure` → aviso `SubscriptionPaymentFailed` (já existe). Sem portal, a única saída do organizador é assinar de novo.

## 6. Acceptance Criteria

- [ ] Given `Provider=Stripe` sem uma das três variáveis, When a API sobe, Then falha sem imprimir valores.
- [ ] Given a chave `sk_live_` em `Development`, When a API sobe, Then falha.
- [ ] Given um webhook com assinatura válida do Stripe (vários `v1`), When processado, Then vira o evento interno correto; com assinatura inválida/expirada, Then `null`.
- [ ] Given cada status do Stripe, When `GetSubscriptionAsync`, Then o mapeamento de R5.
- [ ] Given falha do Stripe, When checkout ou cancelamento, Then `503`; When o webhook não consegue reler o estado, Then `5xx`; em nenhum caso há segredo em log nem em resposta.
- [ ] Given o roteiro de sandbox de R9, When executado por Bruno, Then cada etapa fica registrada no `QA.md`.
- [ ] `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint` e os E2E de assinatura continuam verdes com `Billing:Provider=Fake`.

## 7. O que fazer

1. Ler `BillingOptions`, o guard de `Program.cs` e `SubscriptionsModuleExtensions` e registrar `StripeBillingGateway` quando `Provider=Stripe`.
2. Implementar o adaptador com `HttpClient` tipado (`https://api.stripe.com`, timeout de 10 s, cabeçalho `Stripe-Version` fixo, `Authorization: Bearer`).
3. Estender `WebhookSignature` para aceitar vários `v1`, sem enfraquecer a tolerância nem a comparação em tempo constante.
4. Mapear eventos e estados (R4, R5) com testes de unidade sobre JSON de exemplo.
5. Testar o adaptador com um `HttpMessageHandler` falso (nenhuma rede nos testes).
6. Escrever o ADR 0040 e atualizar os documentos (R10).
7. Entregar o roteiro de sandbox (R9) para Bruno executar quando tiver a conta.

## 8. O que não fazer

- Não adicionar o pacote `Stripe.net`.
- Não confiar no corpo do webhook para o estado (sempre `GetSubscriptionAsync`).
- Não enviar e-mail, nome ou dado de partida ao Stripe.
- Não registrar em log chave, segredo, corpo bruto do webhook ou ids do Stripe; ids do gateway nunca saem na API.
- Não ligar `Billing__Provider=Stripe` em produção nesta spec.
- Não implementar o portal do cliente.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                       | Mitigação                                                                                                          |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------ |
| Dependência | Conta Stripe (Brasil) com verificação do titular; Bruno ainda não tem conta                                                      | A implementação segue com testes sem rede; R9 e a virada para produção esperam a conta (não bloqueia o código)     |
| Dependência | Webhook público: o Render free hiberna e pode atrasar a entrega                                                                  | O Stripe reenvia com backoff; o job de reconciliação e o direito por prazo cobrem                                  |
| Risco       | A API do Stripe muda de forma (ex.: `current_period_end` mudou de lugar entre versões)                                           | Fixar `Stripe-Version` no cabeçalho e registrar a versão no ADR; testes com JSON dessa versão                       |
| Risco       | Cobrança de pessoas reais com bug no estado local                                                                                | Sandbox primeiro (R9); `Provider=None` continua o padrão; virar a chave é decisão explícita de Bruno               |
| Risco       | Cartão recusado sem portal: o organizador perde o benefício sem como trocar o cartão                                             | Limite aceito por Bruno; aviso de falha de pagamento já existe; reavaliar o portal se virar queixa                  |
| Risco       | Segredos do Stripe vazando por log ou exceção                                                                                    | R7; revisão de logs no teste; chaves só em variável de ambiente (Render), nunca no repositório                      |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** `dotnet test Fecha11.slnx --filter "FullyQualifiedName~Billing|FullyQualifiedName~Stripe"`, `dotnet format Fecha11.slnx --verify-no-changes`, `npm run lint` e `npx playwright test e2e/subscription*.spec.ts` (com `Fake`).
- **Evidência esperada:** suíte verde sem rede; registro do roteiro de sandbox (R9) no `QA.md`.
- **Comportamento observável:** em sandbox, assinar com cartão de teste ativa o benefício; cancelar mantém até o fim do período; falha de pagamento encerra com aviso.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                  | Impacto                                                         | Bloqueante?                                        | Quem decide |
| ------------------------------------------------------------------------------------------------------------------ | --------------------------------------------------------------- | -------------------------------------------------- | ----------- |
| Decisão: HttpClient direto, sem `Stripe.net` (2026-12-18)                                                          | Mais código nosso, nenhuma dependência nova                     | —                                                  | Bruno       |
| Decisão: R$ 19,90/mês, cartão, BRL (2026-12-18)                                                                    | Preço é criado no painel do Stripe; texto vem de configuração   | —                                                  | Bruno       |
| Decisão: sem portal do cliente (2026-12-18)                                                                        | Quem tem cartão recusado só cancela e assina de novo            | —                                                  | Bruno       |
| Criar a conta Stripe (Brasil), o produto e o preço de R$ 19,90/mês, e as chaves de teste                           | Sem isso, R9 não roda e a produção não liga                     | Não para o código; sim para R9 e para ligar em produção | Bruno       |
| Premissa: versão da API do Stripe fixada na implementação e registrada no ADR 0040                                 | Evita quebra silenciosa de contrato                             | Não                                                | Quem implementa |
| Premissa: não enviar e-mail ao Stripe (o checkout coleta)                                                          | Recibo e comunicação do Stripe ficam com o e-mail digitado lá   | Não                                                | Bruno (confirmar) |
| Quando ligar `Billing__Provider=Stripe` em produção, com chaves reais                                              | Passa a cobrar pessoas reais                                    | Sim, para a virada                                 | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                  | Motivo                                                            |
| ---------- | -------------------------------------------- | ----------------------------------------------------------------- |
| 2026-12-18 | Spec criada a partir do quiz com Bruno       | Fecha a pendência do adaptador Stripe deixada pela spec 0029 (§10) |
