# Plano — Email Notifications

- **Status:** concluído — mesclado na `main` (PR #25); histórico anterior: em implementação (código, testes e docs concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados; PR a abrir). Advisor do plano: APROVADO COM AJUSTES, incorporados em "Revisão do Advisor", que prevalece sobre o texto acima quando divergir
- **Slug:** email-notifications
- **Spec:** `.specs/0019-email-notifications.md`
- **Data:** 2026-12-11
- **Branch:** `feat/0019-email-notifications`, criada de `feat/0018-in-app-notifications` (c1bdbd8; PRs #22, #23 e #24 ainda abertos — PRs encadeados). O PR terá base `feat/0018-in-app-notifications` até o #24 ser mesclado.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como nas specs 0010–0018.

## Contexto

- `0018` entregou a entidade `Notification` (módulo `Notifications`), o contrato `INotificationPublisher` (síncrono, só `Add` no `DbContext`, mesma transação do evento de negócio) e o job recorrente de lembrete (insert por SQL cru com `ON CONFLICT`). Tipos: 9 valores de `NotificationTypes` (8 eventos da spec + `WaitlistInvited`).
- `Notification.PayloadJson` guarda só ids/dados não pessoais; texto/link são renderizados na leitura por `NotificationRenderer` (nomes via `IUserDisplayNameLookup`, ocorrência via `IOccurrenceSummaryLookup`).
- E-mail de 0002/0004: `IVerificationEmailSender`/`IPasswordResetEmailSender` (Identity), implementação Resend com `HttpClient` tipado + fake em memória só em `Development`; fora de `Development` o host falha sem `RESEND_API_KEY` (fail-closed). **A credencial do Resend já é exigida desde a 0002: esta spec não adiciona credencial nova.** Hangfire já em uso (storage Postgres; `Hangfire:StartServer` desligado nos testes; job recorrente `match-reminders` registrado só com servidor ligado).
- Os gatilhos de 0018 publicam dentro da transação de negócio e o lembrete grava por SQL cru (sem passar pelo publisher). Não existe hook "depois do commit".

## Objetivo

Enviar por e-mail (Resend) cada notificação in-app dos 8 eventos, com template por tipo no tom de `BRAND.md` e link de volta, de forma assíncrona e isolada (falha de e-mail nunca desfaz nem bloqueia a ação original), **sem criar segunda fonte de "quando notificar"**: a linha `Notification` é a única fonte; o e-mail é um segundo canal sobre ela (padrão outbox).

## Não-objetivos

Novos gatilhos/eventos, preferência de opt-out por tipo, digest/agrupamento (premissa da spec: um e-mail por evento), reenvio manual, push (0020), webhook de entrega/bounce do Resend, fila externa, dashboard do Hangfire.

## Usuários e permissões

Sem endpoint novo para o usuário. Destinatário = `Notification.UserId` (mesmo da notificação in-app). O endereço vem do Identity por contrato novo; usuário anonimizado/sem e-mail confirmado é ignorado (não envia, marca como `Skipped`). Nenhum e-mail/PII em log, em payload ou em resposta.

## Fluxos e estados

- **Feliz:** evento → `Notification` (mesma transação, `EmailStatus = Pending`) → job recorrente `SendNotificationEmailsJob` (a cada minuto) reivindica um lote (`FOR UPDATE SKIP LOCKED`, status `Sending`, `EmailAttempts+1`), renderiza assunto/corpo, envia via Resend, marca `Sent` + `EmailSentAt`.
- **Falha de envio:** o item volta a `Pending` enquanto `EmailAttempts < 3` (próxima rodada), senão `Failed`; log de erro sem PII (id da notificação, tipo, tentativa). A ação original já foi comitada e nunca é afetada (R4). Falha de um item não impede os demais.
- **Sem destinatário válido** (usuário anonimizado, sem e-mail): `Skipped` (sem retry).
- **Tipo desconhecido:** `Skipped` com log (não envia texto genérico).
- **Concorrência/retry do job:** a reivindicação atômica evita duplicar entre servidores; queda entre `Sending` e o resultado deixa o item em `Sending` (at-most-once, **aceito e documentado**: um e-mail perdido é preferível a um duplicado repetido).

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite (resumo) |
|---|---|---|---|
| R1 | E-mail para cada um dos 8 eventos (9 tipos) | Must | Cada tipo de `NotificationTypes` gera exatamente 1 e-mail ao destinatário certo quando o job roda, vindo do mesmo gatilho de 0018 |
| R2 | Template por tipo | Must | Assunto e corpo específicos por tipo; tipo desconhecido não envia |
| R3 | Envio assíncrono | Must | A resposta da ação de origem não espera o envio; o envio só ocorre no job |
| R4 | Falha isolada | Must | Sender falhando: a ação original continua válida, outros itens do lote seguem, item reenfileirado até 3 tentativas, depois `Failed` |
| R5 | Tom de marca | Must | Textos em pt-BR, vocabulário do futebol amador (`BRAND.md`) |
| R6 | Link de volta | Must | Link absoluto `{Web:BaseUrl}/matches/{id}[?occurrenceId=…][#pedidos]`, o mesmo do feed in-app; login exigido como em 0009 |

## Contratos de dados

- **Migration `AddNotificationEmailOutbox` (aditiva):** `Notifications.EmailStatus smallint NOT NULL DEFAULT 0` (0 = `None`/legado, 1 = `Pending`, 2 = `Sending`, 3 = `Sent`, 4 = `Skipped`, 5 = `Failed`), `EmailAttempts smallint NOT NULL DEFAULT 0`, `EmailSentAt timestamptz NULL`, índice parcial `(CreatedAt) WHERE "EmailStatus" IN (1,2)` para o job. **Sem backfill:** as linhas existentes ficam em `0 = None` por default de coluna (nunca viram `Pending`), então nenhum e-mail retroativo é disparado no deploy; só código novo grava `Pending`.
- `NotificationPublisher` passa a gravar `EmailStatus = Pending`; o INSERT cru do lembrete idem.
- **Contrato Shared novo:** `Shared/Contracts/Users/IUserEmailLookup` (`GetDeliverableEmailsAsync(userIds)` → `IReadOnlyDictionary<Guid,string?>`, `null` para anonimizado/sem e-mail), implementado em Identity (`UserManager`/`DbContext`, sem tracking, em lote).
- **PII:** o e-mail do destinatário é lido no momento do envio, nunca gravado em `Notification`; não é logado.

## Integrações

Resend `POST /emails` com `HttpClient` tipado (mesma `BaseAddress`/`Bearer` de 0002), `INotificationEmailSender` (módulo Notifications) + `ResendNotificationEmailSender`; fake em memória só em `Development` com endpoint de dev `GET /api/v1/dev/last-notification-email?to=` (mesmo padrão de 0002/0004). Timeout do `HttpClient` 10 s; retry = o próprio reenfileiramento por tentativas (sem retry interno). Idempotência: reivindicação atômica + status. `Web:BaseUrl` (config; em `Development` padrão `http://localhost:3000`, fora dele obrigatório — fail-closed se ausente, como a chave).

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| D-1: outbox na própria `Notification` + job recorrente (polling de 1 min) em vez de enfileirar um job Hangfire por e-mail no publisher | decidido (recomendação) | O publisher não salva (transação alheia) e o lembrete grava por SQL cru; só o outbox cobre os 9 tipos com uma fonte única e sem "depois do commit" artificial |
| D-2: a primeira entrega pode atrasar até ~1 min | premissa da spec ("assíncrono") | Reduzível depois (enfileirar job imediato pós-commit) sem mudar o contrato |
| D-3: at-most-once após queda no meio do envio | decisão documentada | Evita e-mail duplicado repetido; item `Sending` órfão não é reenviado |
| P-1: um e-mail por evento, sem digest | premissa da spec (não bloqueante) | |
| P-2: sem opt-out nesta spec | não-objetivo da spec | Dívida LGPD/UX a registrar em `DATA.md`/`SECURITY.md` |
| P-3: sem backfill; linhas antigas = `None` | decidido | Evita e-mail retroativo |
| P-4: servidor Hangfire hibernando (Render free) atrasa e-mails e lembretes | risco herdado de 0018 | Mesma pergunta aberta de 0018 |
| P-5: remetente `Fecha11 <notificacoes@fecha11.app>` | premissa não confirmada, vetável | Mesmo domínio ainda a verificar no Resend |

## Abordagem

1. Fundação: migration, `EmailStatus` no modelo, publisher/lembrete gravando `Pending`, `IUserEmailLookup`, `INotificationEmailSender` + Resend + fake, config `Web:BaseUrl`.
2. Renderização de e-mail por tipo (assunto/HTML/texto) reutilizando os dados já resolvidos de `NotificationRenderer`, com escape HTML de todo dado dinâmico.
3. Job `SendNotificationEmailsJob` (reivindicação, envio, estados, falha isolada) + registro recorrente.
4. Docs, ADR 0020, revisão do Advisor.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: migration + `EmailStatus`, publisher e lembrete gravam `Pending`, `IUserEmailLookup`, sender (Resend + fake + endpoint dev), config | R1 (base) | Integração: publisher e job de lembrete criam `Pending`; linhas antigas `None`; lookup (anonimizado → `null`); migration aplicável; DI resolve | concluída — migration + outbox, lookup, sender; 14 testes novos |
| 2 | Back: templates por tipo + `SendNotificationEmailsJob` + registro recorrente + falha isolada | R1–R6 | Integração (fake sender): 1 e-mail por cada um dos 9 tipos com destinatário/assunto/link corretos; não duplica em 2 execuções; falha do sender (R4: ação de origem ok, outros itens enviados, 3 tentativas → `Failed`); anonimizado → `Skipped`; tipo desconhecido → `Skipped`; HTML escapado (nome com `<script>`); nenhuma PII em log | concluída — job, templates, 23+ testes (9 tipos, concorrência, R4, XSS, logs) |
| 3 | Fim a fim: aprovar reserva gera notificação in-app e e-mail (Playwright, via endpoint dev) | R1, R6 | E2E Playwright: solicitante é aprovado → após rodar o job (endpoint de dev de disparo, só `Development`) `last-notification-email` traz o link da partida | concluída — Playwright `notificacoes-email.spec.ts` 2/2 (2 rodadas) + `notifications.spec.ts` 5/5 |
| 4 | Docs + ADR 0020 + mapa P1 + revisão final do Advisor | — | Gates completos | concluída — ADR 0020 (`proposto`), docs, revisão final do Advisor (A1–A3, O1–O4 aplicados); gates: `dotnet test` 896/896, `dotnet format` limpo, web lint/tsc/Vitest 669/build verdes |

## Arquivos previstos

`src/Modules/Notifications/**` (Domain/`NotificationEmailStatus`, Infrastructure/config + migration no host, Application/`NotificationEmailRenderer`, `SendNotificationEmailsJob`, Infrastructure/`ResendNotificationEmailSender`, `FakeNotificationEmailSender`, `INotificationEmailSender`), `src/Shared/Contracts/Users/IUserEmailLookup.cs`, `src/Modules/Identity/**` (implementação do lookup), `src/Api/Program.cs` (DI, recorrente, endpoint dev), `src/Api/Migrations/**`, testes em `src/Tests/Fecha11.Api.Tests/Notifications/`, `web/e2e/`, `.docs/*`, `.adrs/0020-*.md`.

## Testes

Integração com Postgres real em banco vazio dedicado (`fecha11_test0008`, nunca `fecha11_dev`; porta 5432 ocupada → Postgres temporário na 5440 com `ConnectionStrings__Fecha11Db` e `FECHA11_TEST_DB_CONNECTION`, aplicar TODAS as migrations); sender fake injetado; `TimeProvider` fixo. Playwright por arquivo. Testers rodam em primeiro plano.

## Riscos e rollback

- Migration aditiva: rollback = reverter o commit + `dotnet ef database update <anterior>`. Em produção a migration é manual e **precisa ser aplicada antes do deploy do código** (colunas novas lidas/gravadas).
- Sem `Web:BaseUrl` os links quebrariam → fail-closed fora de `Development`.
- Volume do Resend (cota free A DEFINIR): sem digest, um e-mail por evento (série já gera 1 por usuário por operação em 0018).
- Hibernação do Render atrasa envios (P-4).

## Critério de pronto

Gates de `QA.md` verdes; 9 tipos com e-mail testado; R4 provado; E2E verde; ADR 0020 `proposto`; PR aberto contra `feat/0018-in-app-notifications` sem merge.

## Perguntas abertas

Nenhuma bloqueante. A cota do Resend e o opt-out ficam como dívida documentada.

## Revisão do Advisor (prevalece sobre o texto acima)

Nenhuma pendência bloqueante (RULES §8): sem credencial nova (`RESEND_API_KEY` já é exigida desde 0002), coluna `NOT NULL DEFAULT 0` sem reescrever dados não é backfill, sem dependência nova. Ajustes obrigatórios:

1. **`FRONTEND_URL`, não `Web:BaseUrl`** (já existe: `INFRASTRUCTURE.md`, jobs de 0002/0004, CORS). Fora de `Development`: obrigatória, URI absoluta, `https`, sem barra final; fail-closed **depois** dos blocos fail-closed existentes (ordem de falha dos testes atuais). `VerificationTestFactory` ganha um `FRONTEND_URL` de teste. Nunca embutir `?redirect=` no link.
2. **"Entregável" = `Email != null && EmailConfirmed`** (a anonimização ainda não existe no código; a futura spec de exclusão deve deixar o placeholder não entregável). Teste "sem e-mail confirmado → `Skipped`" substitui o de "anonimizado".
3. **Claim** num único `WITH … FOR UPDATE SKIP LOCKED … UPDATE … RETURNING` via `Database.SqlQuery`, autocommit, sem transação aberta durante o envio; resultado por `ExecuteUpdateAsync` guardado por `EmailStatus = Sending`; try/catch por item.
4. **Órfãos:** coluna `EmailClaimedAt`; início de cada rodada passa `Sending` com mais de 15 min para `Failed` (log de aviso sem PII). At-most-once observável.
5. **Retry com espera:** `EmailNextAttemptAt` (1 e 5 min, 3 tentativas); 4xx permanente (≠429) → `Failed`; 429/5xx → fila; lote pequeno, envio sequencial.
6. **TTL:** `Pending` com mais de 24 h (configurável `Notifications:EmailMaxAgeHours`) e `MatchReminder` de ocorrência já iniciada → `Skipped`.
7. INSERT cru de `SendMatchRemindersJob` grava `"EmailStatus" = 1`. Job novo: `[AutomaticRetry(Attempts = 0)]` + `AddScoped` explícito.
8. **Templates:** `HtmlEncoder` em todo dado dinâmico (inclusive `href`), assunto sem caracteres de controle e truncado (~150), resolução em lote de nomes/resumos/link compartilhada com `NotificationRenderer` (extrair, sem divergir), sem fallback genérico (tipo desconhecido → `Skipped`), rodapé informativo sem link de opt-out.
9. **Gatilho de dev do E2E:** `POST /api/v1/dev/run-notification-emails`, minimal API dentro do `if (IsDevelopment())`, executa o job direto num escopo novo; E2E lê o fake com `expect.poll`. Teste de que as rotas dev não existem em `Production`.
10. **Testes extras:** execução concorrente não duplica; rollback de negócio sem linha/e-mail; órfão → `Failed`; TTL; assunto com CR/LF; `Production` registra o sender Resend; fail-closed de `FRONTEND_URL`; publisher grava `Pending` explicitamente (sentinela `None` do EF).
11. **Logs:** um resumo por rodada (reivindicados/enviados/retry/falhos/ignorados); nunca e-mail, assunto, corpo nem corpo de resposta do Resend.
12. **Docs (fatia 4):** `SECURITY.md`/`DATA.md` (nome de terceiros e da partida vão ao Resend, critério de entregável, dívida de opt-out), `OBSERVABILITY.md`, `INTEGRATIONS.md`, `INFRASTRUCTURE.md` (`FRONTEND_URL` obrigatória), `QA.md`. A evidência "e-mail real recebido" (spec §10) fica como **verificação manual do responsável** após provisionar Resend e domínio — registrar no PR.

Colunas finais do outbox: `EmailStatus smallint`, `EmailAttempts smallint`, `EmailClaimedAt`, `EmailNextAttemptAt`, `EmailSentAt` (todas aditivas; índice parcial para `EmailStatus IN (1,2)`).

## Pendências e verificação manual

Fatia 4 (documentação) registrada em ADR 0020 (`proposto`) e nos `.docs/` (`INTEGRATIONS`, `INFRASTRUCTURE`, `SECURITY`, `DATA`, `OBSERVABILITY`, `API`, `QA`, `TESTING`, `ARCHITECTURE`). Nenhuma pendência bloqueante (`RULES.md` §8).

- **Verificação manual do responsável (evidência da spec §10, "e-mail real recebido"):** não é automatizável nem foi feita pelo agente. Depois de provisionar o Resend (conta e `RESEND_API_KEY` reais) e **verificar o domínio `fecha11.app`** (remetente `Fecha11 <notificacoes@fecha11.app>`, premissa P-5), com `FRONTEND_URL` https e a migration `AddNotificationEmailOutbox` aplicada, o responsável pede vaga numa partida com dois usuários reais e confirma que o e-mail chega à caixa de entrada com assunto, tom e link corretos. Registrar o resultado no PR. Os testes automatizados usam o sender fake.
- **Dívida: opt-out/preferência.** Sem descadastro nem preferência por tipo ou canal (não-objetivo da spec); rodapé sem link de opt-out. Risco LGPD/UX; decisão de produto futura (`SECURITY.md`, `DATA.md`).
- **Cota do Resend: A DEFINIR.** Free tier sem limite confirmado (`INTEGRATIONS.md`); um e-mail por evento, sem digest. Pode exigir upgrade se o volume crescer.
- **Hibernação do Render free (P-4).** Dormindo, o job não roda: e-mails e lembretes atrasam (e passam a `Skipped` após `Notifications:EmailMaxAgeHours`, padrão 24). Opções: aceitar, ping externo, instância paga; decisão de Bruno, não bloqueante.
- **Retenção A DEFINIR.** As colunas `Email*` acompanham a retenção da `Notification` (sem expurgo).
- **Deploy:** aplicar a migration `AddNotificationEmailOutbox` em produção **antes** do deploy do código; `FRONTEND_URL` https sem barra final obrigatória fora de `Development`.
- **Checklist de deploy (`FRONTEND_URL`):** conferir no Render que está `https`, sem barra final, sem query e sem fragmento. O CORS aceitava barra final; a regra nova derruba o host (fail-closed).
- **Outros limites aceitos:** `Sent` = aceito pelo Resend (sem webhook de bounce); at-most-once com órfão em `Failed`; registro do recorrente `notification-emails` sem teste com o servidor ligado; copy dos e-mails não conferida contra o `BRAND.md`.
