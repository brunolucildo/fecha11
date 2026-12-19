# Observabilidade — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — logs via `Microsoft.Extensions.Logging` (console) existem, sem Serilog; APM/traces e demais itens A DEFINIR continuam alvo
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## Os três sinais e o caminho de cada um

| Sinal    | Ferramenta                                                                                                                                      | Caminho                                                                              |
| -------- | ----------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------ |
| Logs     | `Microsoft.Extensions.Logging` (console; níveis em `appsettings`); **sem Serilog nem sink de arquivo**; Serilog/campos estruturados ⚠ A DEFINIR | Render e Vercel expõem logs nativos da plataforma; sem agregador externo pago no MVP |
| Métricas | Nenhuma ferramenta de APM paga no MVP                                                                                                           | ⚠ A DEFINIR: revisitar se o orçamento mudar ou o tráfego crescer — dono: Bruno       |
| Traces   | Nenhuma ferramenta dedicada no MVP                                                                                                              | ⚠ A DEFINIR: mesma condição acima — dono: Bruno                                      |

Decisão explícita (rodada de qualidade/operação, 2026-12-04): sem ferramenta de APM paga agora, dado o orçamento zero. Logging estruturado é o sinal prioritário no MVP.

## Convenções de nomes e labels

⚠ A DEFINIR: adoção do Serilog (hoje inexistente no código) e convenção exata de campos estruturados (ex.: `UserId`, `MatchId`, `OccurrenceId`, `CorrelationId`) — impacto: baixo, não bloqueante — dono: Bruno, a confirmar na spec de fundação do projeto. Recomendação a aplicar quando a spec chegar: todo log de uma operação de domínio carrega o identificador da entidade envolvida, nunca dado pessoal (ver abaixo).

## O que nunca é logado

Regra fixa (decidida): **nunca logar** senha, token de sessão, endereço completo, data de nascimento completa, telefone. Logs podem referenciar um usuário pelo `UserId`, nunca pelos campos de PII acima. **Foto de perfil (spec 0034):** nunca logar a chave do objeto (`avatars/...`), a URL pública, o nome do arquivo enviado nem os bytes; falhas de upload/remoção logam só uma mensagem fixa sobre o tipo da falha, sem `UserId`, chave nem URL. O cliente HTTP do Supabase Storage tem os loggers padrão do `IHttpClientFactory` removidos (eles registrariam a URI completa do objeto).

**Cobrança (spec 0039, ADR 0040):** nunca logar `STRIPE_SECRET_KEY` (`sk_`/`rk_`), `Billing:WebhookSecret` (`whsec_`), o corpo bruto do webhook, o `error.message` do Stripe nem ids do Stripe (`sub_`, `cus_`, `cs_`) ou URL/URI de chamada que os contenha. Falhas do Stripe logam só o status HTTP e `error.type`/`error.code`; o aviso de `api_version` divergente do evento não leva ids. O cliente HTTP do Stripe tem os loggers padrão do `IHttpClientFactory` removidos (`RemoveAllLoggers`, eles registrariam a URI com `sub_…`); a exceção do gateway tem mensagem fixa porque o Hangfire grava mensagem e stack trace no banco. Teste de integração captura os logs e confere a ausência de `sk_`, `rk_`, `whsec_`, `sub_`, `cus_` e `cs_`.

## Instrumentação (onde e como)

- Toda operação que muda estado de reserva (criar, aprovar, rejeitar, cancelar, remover) gera um log estruturado com o evento, o `UserId` envolvido e o `OccurrenceId`.
- Toda falha de integração externa (Google Maps, Resend, Supabase Storage) é logada com o nome da integração e o tipo de falha, nunca com a chave de API usada.
- Jobs do Hangfire logam início, sucesso e falha de cada execução. **Spec 0018:** `SendMatchRemindersJob` loga `Information` no início (antecedência em horas), `Information` no fim (nº de ocorrências na janela e de lembretes criados) e `Error` com a exceção em caso de falha (re-lançada para o retry do Hangfire); **só contagens e números, nunca nomes** nem dados pessoais. A publicação de notificação nos fluxos de reserva/partida não loga por si (o log do evento de negócio já existe); falha do `INSERT` aparece como o `500` da própria operação.
- **Spec 0019:** `SendNotificationEmailsJob` loga **um resumo `Information` por rodada** (reivindicados, enviados, para nova tentativa, falhos, ignorados, órfãos e expirados: só contagens), `Warning` com a contagem de órfãos (`Sending` há mais de 15 min marcados `Failed`) e, por item com problema, `Warning`/`Information` só com `NotificationId`, `Type`, tentativa e tipo da exceção; `Error` com a exceção se a rodada falhar. **Nunca logar** endereço de e-mail do destinatário, assunto, corpo (HTML ou texto), nome de terceiros nem o corpo da resposta do Resend (a exceção de envio só diz "HTTP {status}", "falha de rede" ou "tempo esgotado"). Teste cobre que o log não contém e-mail nem assunto.

## Falhas: observabilidade nunca derruba o produto

Uma falha ao gravar log, métrica ou trace nunca pode interromper uma requisição do usuário — logging é best-effort e isolado (try/catch em volta da instrumentação, nunca dentro do caminho crítico de uma transação de reserva).

## Como testar observabilidade

⚠ A DEFINIR: se e como testes automatizados verificam que um log crítico foi emitido (ex.: aprovação de reserva gera o log esperado) — impacto: baixo, não bloqueante — dono: Bruno, a decidir na spec de fundação.

## Como consultar

⚠ A DEFINIR: sem ferramenta de agregação paga, a consulta no MVP é direta nos logs nativos de Render/Vercel — dono: Bruno, documentar o passo a passo real quando o projeto for provisionado.

## Alertas e dashboards

Nenhum alerta ou dashboard automatizado no MVP (decorre de "sem meta formal de SLA/SLO", `ARCHITECTURE.md`/`INFRASTRUCTURE.md`). Revisitar se e quando houver tráfego real e/ou orçamento para uma ferramenta de APM.

## Decisões e premissas

| Item                                                                                              | Estado                                         | Origem                                   | Impacto                            | Dono (se pendente) |
| ------------------------------------------------------------------------------------------------- | ---------------------------------------------- | ---------------------------------------- | ---------------------------------- | ------------------ |
| Serilog (alvo, **não implementado**; hoje só `Microsoft.Extensions.Logging`), sem APM pago no MVP | decidido                                       | Rodada de qualidade/operação, 2026-12-04 | Define a instrumentação disponível | —                  |
| O que nunca é logado                                                                              | decidido                                       | Rodada de qualidade/operação, 2026-12-04 | Regra de todo o código que loga    | —                  |
| Convenção de campos estruturados                                                                  | A DEFINIR                                      | Não decidido, não bloqueante             | Baixo                              | Bruno              |
| Teste automatizado de observabilidade                                                             | A DEFINIR                                      | Não decidido, não bloqueante             | Baixo                              | Bruno              |
| Alertas/dashboards                                                                                | Fora do MVP (consequência de "sem SLA formal") | Rodada de qualidade/operação, 2026-12-04 | Revisitar com tráfego real         | Bruno              |
