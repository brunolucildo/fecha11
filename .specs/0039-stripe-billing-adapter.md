# 0039 — Adaptador Stripe para a assinatura do organizador

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** implementada; R9 pendente (evidência em sandbox) (2026-12-18). Código entregue (fatias 1–5); R9 depende de execução manual por Bruno, que aguarda a conta Stripe; ADR 0040 aceito (Bruno Silva, 2026-12-18); Stripe segue desligado em produção.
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
- Estado de retorno do checkout na tela `/assinatura` (confirmando o pagamento enquanto o webhook não chega), porque o webhook real pode levar alguns segundos.
- Evidência em sandbox do Stripe (chaves de teste) e atualização dos documentos.

### Fora do escopo

- Portal do cliente do Stripe (trocar cartão, ver faturas): **decisão de Bruno, 2026-12-18**. Limite conhecido: quem tiver o cartão recusado não consegue trocá-lo; só cancela e assina de novo.
- Pagamento de partida (spec `0028`/pagamento manual), outros gateways, Pix e boleto (não atendem cobrança recorrente), cupons, trial, reembolso, nota fiscal e impostos.
- Mudar qualquer regra de negócio da `0029` (limite de 3 partidas, destaque, carência, reconciliação): o adaptador só alimenta a porta.
- Virar a chave de produção (`Billing__Provider=Stripe` no Render com chaves reais): é decisão separada de Bruno depois da evidência em sandbox.

## 2. Contexto

A `0029` entregou a assinatura do organizador com uma porta de gateway e dois provedores: `None` (padrão, assinatura desligada) e `Fake` (só em `Development`). Em produção a funcionalidade fica desligada porque não há meio real de pagar; `Billing:Provider=Stripe` hoje derruba a subida de propósito (ADR 0033). A porta já foi desenhada para o Stripe: o verificador de webhook usa o formato `t=<unix>,v1=<hex>` (HMAC-SHA256 sobre `"<t>.<corpo>"`, tolerância de 5 min) e o estado é sempre relido do gateway (`GetSubscriptionAsync`), nunca confiado do corpo do evento.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                               |
| ------------------------ | ------------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador que quer mais de 3 partidas ativas e destaque na busca; Bruno (receita)                     |
| Decisão ou ação que muda | O organizador passa a poder pagar de verdade; a assinatura deixa de ser só simulada                     |
| Resultado esperado       | `Billing:Provider=Stripe` funciona ponta a ponta em sandbox e fica pronto para ser ligado em produção   |
| Métrica de sucesso       | Roteiro de sandbox completo (assinar, webhook, cancelar, falha de pagamento) com o estado local correto |

## 4. Requisitos

| ID  | Requisito                   | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| --- | --------------------------- | ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Configuração fail-closed    | Must       | Given `Billing:Provider=Stripe`, When faltar `STRIPE_SECRET_KEY`, `Billing:StripePriceId` ou `Billing:WebhookSecret` (que deve começar com `whsec_`), ou a chave não começar com `sk_`/`rk_`, ou o preço não começar com `price_`, Then a API não sobe, com mensagem sem valores. Em `Development`, chave `sk_live_`/`rk_live_` também impede a subida.                                                                                                                                                                                                                                                                          |
| R2  | Checkout                    | Must       | Given um organizador sem assinatura em vigor, When pede o checkout, Then é criada uma Checkout Session (modo assinatura, o preço configurado, `client_reference_id` e `subscription_data.metadata.user_id` = id do usuário, idioma `pt-BR`, URL de sucesso `FRONTEND_URL/assinatura?checkout=sucesso` e de cancelamento `FRONTEND_URL/assinatura?checkout=cancelado`) e a resposta traz só uma URL `https://checkout.stripe.com/…`. A chamada usa chave de idempotência.                                                                                                                                                         |
| R3  | Webhook assinado            | Must       | Given uma requisição ao webhook com `Billing:Provider=Stripe`, When o cabeçalho `Stripe-Signature` for inválido, expirado (> 5 min) ou ausente, Then `ParseWebhook` devolve `null` e a API responde `400 invalid-signature` como hoje. O controller lê hoje só `X-Billing-Signature` (provedor `Fake`): passa a ler o cabeçalho do provedor ativo, e o `Fake` continua como está. Aceita vários `v1` no cabeçalho (rotação de segredo). Comparação em tempo constante.                                                                                                                                                           |
| R4  | Tradução dos eventos        | Must       | Given um evento válido, Then `checkout.session.completed` → `checkout.completed` (usuário vindo só de `client_reference_id`, assinatura de `subscription`), `customer.subscription.updated` e `invoice.payment_failed` → `subscription.updated`, `customer.subscription.deleted` → `subscription.ended`; `EventId` = `evt_…`; o id da assinatura vem do campo correto da versão fixa da API (em `invoice.*` ele fica em lugar diferente do de `customer.subscription.*`); qualquer outro tipo é aceito com `200` sem efeito.                                                                                                     |
| R5  | Estado lido do Stripe       | Must       | Given o id de uma assinatura, When `GetSubscriptionAsync`, Then `active`/`trialing` → `Active`; `past_due` → `PastDue`; qualquer outro status (`canceled`, `unpaid`, `incomplete`, `incomplete_expired`, `paused` ou desconhecido) → `Ended`, para nunca conceder benefício sem pagamento confirmado (fail-closed); `CurrentPeriodEnd` lido do campo da versão fixa da API, `CancelAtPeriodEnd` e `EndedByPaymentFailure` (cancelada com motivo `payment_failed`) corretos; `404` do Stripe → `null`.                                                                                                                            |
| R6  | Cancelar no fim do período  | Must       | Given uma assinatura ativa, When o organizador cancela, Then o adaptador envia `cancel_at_period_end=true` (com chave de idempotência); repetir a chamada não falha.                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| R7  | Falha do Stripe não vaza    | Must       | Given timeout (10 s), rede ou resposta 5xx/`429` do Stripe, Then o adaptador lança uma `BillingGatewayException` própria (sem retry cego em POST); checkout e cancelamento respondem `503` (hoje uma exceção do gateway viraria `500`: o caminho `Unavailable` só cobre o provedor desligado); no webhook, falha ao reler o estado devolve `503` (o evento não é registrado como processado, então o Stripe reenvia); no job de reconciliação, a falha é registrada (sem segredo) e o job segue para a próxima assinatura. Nenhum log, resposta ou exceção contém a chave, o segredo do webhook ou ids do Stripe na API pública. |
| R8  | Dados mínimos ao Stripe     | Must       | Given o checkout, When a sessão é criada, Then o único dado nosso enviado é o id opaco do usuário (GUID) e o id do preço; **não** se envia e-mail, nome, telefone nem dados da partida. O Stripe coleta o e-mail no próprio checkout.                                                                                                                                                                                                                                                                                                                                                                                            |
| R9  | Evidência em sandbox        | Must       | Given conta Stripe em modo teste e `stripe listen` encaminhando para `/api/v1/billing/webhook`, When se executa o roteiro (assinar com cartão `4242…`, ver a assinatura ativa e o benefício, cancelar e ver "ativa até o fim do período", falha de pagamento com o cartão de teste que aceita na assinatura e recusa na renovação), Then o estado local espelha cada etapa. A renovação e a falha são simuladas com um Test Clock do Stripe (não dá para esperar um mês). Registrar no `QA.md`.                                                                                                                                  |
| R10 | Documentação e ADR          | Must       | Given a entrega, When se abre a documentação, Then existe ADR 0040 (aceito por Bruno Silva em 2026-12-18) com a decisão HttpClient × SDK e a versão fixa da API do Stripe, e `INFRASTRUCTURE.md`, `INTEGRATIONS.md`, `SECURITY.md` e `QA.md` descrevem variáveis, fluxo de dados, limite do portal, os quatro eventos a assinar no endpoint do webhook (`checkout.session.completed`, `customer.subscription.updated`, `customer.subscription.deleted`, `invoice.payment_failed`), as permissões mínimas da chave restrita (`rk_`: sessões de checkout e assinaturas) e os passos manuais.                                       |
| R11 | Texto do preço              | Should     | Given `Billing:PlanPriceLabel` = "R$ 19,90/mês", Then `/assinatura` mostra esse texto; o valor real vive no Stripe e não está no código.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| R12 | Retorno do checkout na tela | Must       | Given o organizador volta do Stripe com `?checkout=sucesso`, When a assinatura ainda não consta como ativa, Then `/assinatura` mostra "Confirmando seu pagamento" e reconsulta o estado a cada 3 s por até 30 s, passando a mostrar a assinatura ativa assim que o webhook chegar; esgotado o tempo, mostra "Se o pagamento foi feito, a assinatura aparece em instantes" com botão "Atualizar". Com `?checkout=cancelado`, mostra "Pagamento não concluído" e o botão de assinar. Sem o parâmetro, nada muda.                                                                                                                   |

## 5. Fluxos e estados

- **Caminho feliz:** organizador abre `/assinatura` → "Assinar" → API cria a sessão → redireciona ao Stripe → paga → volta a `/assinatura` → o webhook `checkout.session.completed` chega, o servidor relê a assinatura no Stripe e grava o estado → benefícios na hora.
- **Vazio:** sem assinatura, a tela mostra o plano e o botão (como hoje).
- **Carregando:** botão desabilitado enquanto o checkout é criado; ao voltar do Stripe com `?checkout=sucesso`, a tela mostra "Confirmando seu pagamento" e reconsulta (R12). Hoje a tela carrega o estado uma vez, porque o checkout simulado grava na hora; esse comportamento é novo.
- **Erro:** Stripe fora do ar ou timeout → mensagem de indisponibilidade, sem criar estado; webhook inválido → rejeitado sem efeito.
- **Sucesso parcial:** webhook perdido → o job `reconcile-subscriptions` (de hora em hora) relê o estado no Stripe; o direito por prazo (ADR 0033) limita o dano.
- **Cancelamento/retry:** cancelar agenda o fim no período pago; o Stripe reenvia webhooks com falha (a deduplicação por `evt_…` já existe).
- **Pagamento recusado:** o Stripe tenta de novo conforme as regras dele; ao esgotar, cancela por falha de pagamento → `Ended` com `EndedByPaymentFailure` → aviso `SubscriptionPaymentFailed` (já existe). Sem portal, a única saída do organizador é assinar de novo.

## 6. Acceptance Criteria

- [x] Given `Provider=Stripe` sem uma das três variáveis, When a API sobe, Then falha sem imprimir valores.
- [x] Given a chave `sk_live_` em `Development`, When a API sobe, Then falha.
- [x] Given um webhook com assinatura válida do Stripe (vários `v1`), When processado, Then vira o evento interno correto; com assinatura inválida/expirada, Then `null`.
- [x] Given cada status do Stripe, When `GetSubscriptionAsync`, Then o mapeamento de R5.
- [x] Given falha do Stripe, When checkout ou cancelamento, Then `503`; When o webhook não consegue reler o estado, Then `5xx`; em nenhum caso há segredo em log nem em resposta.
- [x] Given `?checkout=sucesso` e o estado ainda `none`, When a API passa a devolver ativa na 3ª consulta, Then a tela troca de "Confirmando seu pagamento" para a assinatura ativa; Given 30 s sem mudança, Then aparece a mensagem com "Atualizar"; Given `?checkout=cancelado`, Then "Pagamento não concluído".
- [x] Given um status `incomplete` ou `unpaid` no Stripe, When `GetSubscriptionAsync`, Then `Ended` e nenhum benefício concedido.
- [ ] Given o roteiro de sandbox de R9, When executado por Bruno, Then cada etapa fica registrada no `QA.md`.
- [x] `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint` e os E2E de assinatura continuam verdes com `Billing:Provider=Fake`.

## 7. O que fazer

1. Ler `BillingOptions`, o guard de `Program.cs` e `SubscriptionsModuleExtensions` e registrar `StripeBillingGateway` quando `Provider=Stripe`.
2. Implementar o adaptador com `HttpClient` tipado (`https://api.stripe.com`, timeout de 10 s, cabeçalho `Stripe-Version` fixo, `Authorization: Bearer`).
3. Estender `WebhookSignature` para aceitar vários `v1`, sem enfraquecer a tolerância nem a comparação em tempo constante, e fazer o `BillingWebhookController` ler o cabeçalho do provedor ativo (`Stripe-Signature` no Stripe).
4. Mapear eventos e estados (R4, R5) com testes de unidade sobre JSON de exemplo.
5. Testar o adaptador com um `HttpMessageHandler` falso (nenhuma rede nos testes).
6. Implementar o estado de retorno da tela `/assinatura` (R12), com Vitest e um E2E com a consulta simulada por `page.route`.
7. Escrever o ADR 0040 e atualizar os documentos (R10).
8. Entregar o roteiro de sandbox (R9) para Bruno executar quando tiver a conta.

## 8. O que não fazer

- Não adicionar o pacote `Stripe.net`.
- Não confiar no corpo do webhook para o estado (sempre `GetSubscriptionAsync`).
- Não enviar e-mail, nome ou dado de partida ao Stripe.
- Não registrar em log chave, segredo, corpo bruto do webhook ou ids do Stripe; ids do gateway nunca saem na API.
- Não ligar `Billing__Provider=Stripe` em produção nesta spec.
- Não implementar o portal do cliente.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                                                                               | Mitigação                                                                                                      |
| ----------- | --------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| Dependência | Conta Stripe (Brasil) com verificação do titular; Bruno ainda não tem conta                                                             | A implementação segue com testes sem rede; R9 e a virada para produção esperam a conta (não bloqueia o código) |
| Dependência | Webhook público: o Render free hiberna e pode atrasar a entrega                                                                         | O Stripe reenvia com backoff; o job de reconciliação e o direito por prazo cobrem                              |
| Risco       | A API do Stripe muda de forma (ex.: `current_period_end` mudou de lugar entre versões)                                                  | Fixar `Stripe-Version` no cabeçalho e registrar a versão no ADR; testes com JSON dessa versão                  |
| Risco       | `invoice.payment_failed` e `customer.subscription.*` guardam o id da assinatura em lugares diferentes, e isso muda entre versões da API | Testes com JSON real da versão fixa para cada tipo de evento                                                   |
| Risco       | Cobrança de pessoas reais com bug no estado local                                                                                       | Sandbox primeiro (R9); `Provider=None` continua o padrão; virar a chave é decisão explícita de Bruno           |
| Risco       | Cartão recusado sem portal: o organizador perde o benefício sem como trocar o cartão                                                    | Limite aceito por Bruno; aviso de falha de pagamento já existe; reavaliar o portal se virar queixa             |
| Risco       | Segredos do Stripe vazando por log ou exceção                                                                                           | R7; revisão de logs no teste; chaves só em variável de ambiente (Render), nunca no repositório                 |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** `dotnet test Fecha11.slnx --filter "FullyQualifiedName~Subscriptions"`, `dotnet format Fecha11.slnx --verify-no-changes`, `npm run lint` e `npx playwright test organizer-subscription` (filtro que casa os dois arquivos; com `Fake`).
- **Evidência esperada:** suíte verde sem rede; registro do roteiro de sandbox (R9) no `QA.md`.
- **Comportamento observável:** em sandbox, assinar com cartão de teste ativa o benefício; cancelar mantém até o fim do período; falha de pagamento encerra com aviso.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                        | Impacto                                                       | Bloqueante?                                             | Quem decide       |
| ---------------------------------------------------------------------------------------- | ------------------------------------------------------------- | ------------------------------------------------------- | ----------------- |
| Decisão: HttpClient direto, sem `Stripe.net` (2026-12-18)                                | Mais código nosso, nenhuma dependência nova                   | —                                                       | Bruno             |
| Decisão: R$ 19,90/mês, cartão, BRL (2026-12-18)                                          | Preço é criado no painel do Stripe; texto vem de configuração | —                                                       | Bruno             |
| Decisão: sem portal do cliente (2026-12-18)                                              | Quem tem cartão recusado só cancela e assina de novo          | —                                                       | Bruno             |
| Criar a conta Stripe (Brasil), o produto e o preço de R$ 19,90/mês, e as chaves de teste | Sem isso, R9 não roda e a produção não liga                   | Não para o código; sim para R9 e para ligar em produção | Bruno             |
| Premissa: versão da API do Stripe fixada na implementação e registrada no ADR 0040       | Evita quebra silenciosa de contrato                           | Não                                                     | Quem implementa   |
| Premissa: não enviar e-mail ao Stripe (o checkout coleta)                                | Recibo e comunicação do Stripe ficam com o e-mail digitado lá | Não                                                     | Bruno (confirmar) |
| Quando ligar `Billing__Provider=Stripe` em produção, com chaves reais                    | Passa a cobrar pessoas reais                                  | Sim, para a virada                                      | Bruno             |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                       | Motivo                                                                                                  |
| ---------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------- |
| 2026-12-18 | Spec criada a partir do quiz com Bruno                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            | Fecha a pendência do adaptador Stripe deixada pela spec 0029 (§10)                                      |
| 2026-12-18 | Refinada (`refine-spec`): R5 fail-closed para `incomplete`/`unpaid`/`paused` (antes `incomplete` virava `PastDue` e concederia benefício sem pagamento); R3 passa a exigir leitura de `Stripe-Signature` (o controller lê só `X-Billing-Signature`); R4 id da assinatura por versão da API; novo R12 (retorno do checkout, escolha de Bruno) porque a tela não reconsultava, ao contrário do que a spec afirmava; R2 com URLs definidas; R9 com Test Clock; R10 com eventos e permissões da chave; Given/When/Then em R8 e R10; nomes de comando e E2E corrigidos | Auditoria contra o código de `0029`                                                                     |
| 2026-12-18 | Implementação concluída; R9 aguarda a conta Stripe                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                | Código, testes e documentação entregues (fatias 1–5); roteiro de sandbox no `QA.md` com status pendente |
