# 0020 — Notificações por e-mail: outbox na própria `Notification` e job recorrente de envio

- **Status:** proposto (aguarda decisão explícita de Bruno Silva; nunca `aceito` sem ela)
- **Data:** 2026-12-11

## Contexto

A spec `0019-email-notifications` envia por e-mail (Resend) os mesmos eventos que a spec `0018` publica no feed in-app (oito eventos mais o convite da lista de espera, nove tipos em `NotificationTypes`), com template por tipo no tom de `BRAND.md` e link de volta, sem criar uma segunda fonte de "quando notificar". Restrições do código existente (ADR 0019):

- `INotificationPublisher.Publish` é **síncrono e só adiciona ao `DbContext` sem salvar**: quem chama grava a transação de negócio. Não existe hook "depois do commit" e o publisher não conhece o `Id` definitivo nem o momento do commit.
- O lembrete (`SendMatchRemindersJob`) grava por **SQL cru** (`INSERT ... ON CONFLICT DO NOTHING`), sem passar pelo publisher.
- O item 4 do ADR 0008 manda que e-mail e efeitos externos rodem de forma assíncrona **depois** do commit, isolados da ação original (falha de e-mail nunca desfaz nem bloqueia a operação).
- A credencial do Resend e o padrão de sender (`HttpClient` tipado, fake em memória só em `Development`, fail-closed fora dele) já existem desde as specs `0002`/`0004`; Hangfire já está em uso (storage Postgres, `Hangfire:StartServer` desligado nos testes). **Esta spec não adiciona credencial nem dependência nova.**
- LGPD: o endereço de e-mail do destinatário é PII e a notificação guarda só ids (ADR 0019, P-1).

## Decisão

1. **Outbox na própria `Notification` + job recorrente, não um job por e-mail.** A linha `Notification` é a fonte única do evento; o e-mail é um segundo canal sobre ela. Colunas aditivas (migration `AddNotificationEmailOutbox`): `EmailStatus smallint NOT NULL DEFAULT 0`, `EmailAttempts smallint NOT NULL DEFAULT 0`, `EmailClaimedAt`, `EmailNextAttemptAt` e `EmailSentAt` (as três `timestamptz NULL`) e o índice parcial `IX_Notifications_EmailOutbox` em `CreatedAt` `WHERE "EmailStatus" IN (1, 2)`. `NotificationPublisher` e o `INSERT` cru do lembrete gravam `EmailStatus = 1` (`Pending`) explicitamente (o valor `None` é o sentinela do EF, então o publisher o atribui sem depender do default). Um job recorrente `SendNotificationEmailsJob` (id `notification-emails`, `Cron.Minutely()`, registrado em `Program.cs` só com `Hangfire:StartServer` ligado, `AddScoped` explícito, `[AutomaticRetry(Attempts = 0)]` porque o próprio outbox é o retry) varre o outbox.
2. **Estados de `EmailStatus` (`NotificationEmailStatus`):** `0 None` (legado, nunca enviado), `1 Pending`, `2 Sending`, `3 Sent`, `4 Skipped` (sem destinatário entregável, tipo sem template, expirado, lembrete de ocorrência já iniciada), `5 Failed`. Transições: `Pending -> Sending` (reivindicação) `-> Sent | Skipped | Failed | Pending` (nova tentativa).
3. **Reivindicação atômica em autocommit.** Um único comando `WITH c AS (SELECT "Id" ... WHERE "EmailStatus" = 1 AND ("EmailNextAttemptAt" IS NULL OR "EmailNextAttemptAt" <= now) ORDER BY "CreatedAt" LIMIT n FOR UPDATE SKIP LOCKED) UPDATE ... SET "EmailStatus" = 2, "EmailAttempts" = "EmailAttempts" + 1, "EmailClaimedAt" = now ... RETURNING ...`, executado por `Database.SqlQuery` em autocommit: **nenhuma transação fica aberta durante a chamada HTTP ao Resend**, e dois servidores nunca pegam o mesmo item. O resultado de cada item é gravado por `ExecuteUpdateAsync` guardado por `EmailStatus = Sending` (sem o token do job: e-mail já enviado precisa do registro mesmo no desligamento), com `try/catch` por item (um item ruim nunca impede os demais). Lote pequeno (`Notifications:EmailBatchSize`, padrão 20), envio sequencial.
4. **At-most-once, com órfãos.** Queda do processo entre `Sending` e o resultado deixa o item em `Sending`. Esse caso **não é reenviado**: no início de cada rodada, `Sending` com `EmailClaimedAt` há mais de **15 min** vira `Failed` (log de aviso só com contagem). Um e-mail perdido e visível como `Failed` é preferível a um duplicado repetido.
5. **Retry com espera e classificação de erro.** Falha transitória (429, 5xx, rede, timeout de 10 s) volta a `Pending` com `EmailNextAttemptAt` = agora + **1 min** (1ª falha) ou **5 min** (2ª), até **3 tentativas** (`EmailAttempts`); na 3ª vira `Failed`. **HTTP 4xx exceto 429 é permanente** (`Failed` na primeira tentativa: repetir não muda a resposta). `NotificationEmailSendException.IsPermanent` carrega a classificação; a mensagem nunca traz e-mail, assunto, corpo nem o corpo da resposta do Resend.
6. **TTL.** No início da rodada, `Pending` com `CreatedAt` mais velho que `Notifications:EmailMaxAgeHours` (padrão **24 h**) e `MatchReminder` pendente de ocorrência que já começou viram `Skipped`: um aviso atrasado demais perdeu o sentido e, depois de uma hibernação longa, não deve disparar uma enxurrada.
7. **Renderização compartilhada com o feed.** A resolução em lote de nomes (`IUserDisplayNameLookup`), resumos de ocorrência (`IOccurrenceSummaryLookup`) e do link foi extraída para `NotificationContentResolver`, usado por `NotificationRenderer` (feed) e `NotificationEmailRenderer` (e-mail): uma só regra de texto/link, sem divergir. O e-mail aplica `HtmlEncoder` a todo dado dinâmico (inclusive `href`), assunto sem caracteres de controle (CR/LF) e truncado em 150 caracteres, corpo `text/plain` além do HTML, rodapé informativo **sem link de opt-out** (não existe preferência, ver Consequências). **Sem fallback genérico:** tipo desconhecido vira `Skipped` com log, nunca um texto vago por e-mail.
8. **Destinatário e PII.** O endereço vem do Identity por contrato novo `IUserEmailLookup.GetDeliverableEmailsAsync(userIds)` (`IReadOnlyDictionary<Guid, string?>`, em lote, sem tracking), lido **no momento do envio**, nunca gravado em `Notification` e nunca logado. "Entregável" = `Email != null && EmailConfirmed` (a anonimização ainda não existe; a futura spec de exclusão deve deixar o placeholder **não** entregável). Sem destinatário entregável: `Skipped`, sem retry. Ao Resend vão o endereço, o assunto e o corpo, que contêm **nome de exibição de terceiros** e **nome da partida**; isso fica registrado em `SECURITY.md`/`DATA.md`.
9. **`FRONTEND_URL` para os links.** O link é `{FRONTEND_URL}/matches/{id}[?occurrenceId=...][#pedidos]`, o mesmo caminho relativo do feed, com login exigido como na spec 0009. Reaproveita a variável já existente (specs 0002/0004). **Fora de `Development` é obrigatória, URI absoluta `https`, sem barra final**: host falha ao subir se não for (fail-closed), **depois** dos demais blocos fail-closed (ordem de falha dos testes atuais). Em `Development` o padrão é `http://localhost:3000`. Nunca se embute `?redirect=` no link (vetor de redirecionamento aberto, ADR 0012).
10. **Sender.** `INotificationEmailSender` (módulo Notifications) com `ResendNotificationEmailSender` (`POST /emails`, mesma `BaseAddress` e `Bearer` de 0002, `HttpClient` com timeout de **10 s**, sem retry interno) e `FakeNotificationEmailSender` em memória só em `Development`. Remetente `Fecha11 <notificacoes@fecha11.app>` (premissa P-5: o domínio ainda precisa ser verificado no Resend).
11. **Sem backfill.** As linhas existentes ficam em `0 = None` pelo default da coluna; só código novo grava `Pending`. Nenhum e-mail retroativo sai no deploy.
12. **Dev/E2E.** Só em `Development`: `GET /api/v1/dev/last-notification-email?to=` (lê o fake) e `POST /api/v1/dev/run-notification-emails` (executa uma rodada do job num escopo novo, `204`); nenhum dos dois é mapeado fora de `Development` (coberto por teste).
13. **Logs.** Um resumo `Information` por rodada (reivindicados, enviados, para nova tentativa, falhos, ignorados, órfãos, expirados) e `Warning` por falha de item só com `NotificationId`, `Type`, tentativa e tipo da exceção. **Nunca** e-mail, assunto, corpo nem corpo de resposta do Resend.
14. **Deploy e rollback.** A migration `AddNotificationEmailOutbox` é aditiva, mas em produção é manual e **precisa ser aplicada ANTES do deploy do código**: o código novo lê e grava as colunas, e sem elas toda ação que publica notificação (e o job) falha. Rollback preferido: reverter o código e manter as colunas (inofensivas); depois remover o recorrente `notification-emails` do storage do Hangfire (sem o código ele falharia a cada minuto por não resolver a classe). `Down` com `dotnet ef database update <anterior>` só remove colunas de controle, mas perde o histórico de envio: confirmar antes (`RULES.md` §7).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Outbox na `Notification` + job recorrente de 1 min (escolhida) | Uma fonte única do evento; cobre os nove tipos, inclusive o lembrete por SQL cru; sem "depois do commit" artificial; sem perda se o processo cair (o estado está no banco); retry, TTL e órfão observáveis por SQL | Latência de até ~1 min na primeira entrega; polling mesmo sem trabalho; coluna de estado em tabela de outro canal | — |
| Enfileirar um job Hangfire por e-mail no publisher | Entrega imediata; padrão já usado em 0002/0004 | O publisher não salva (a transação é de quem chama): enfileirar ali pode disparar antes do commit ou para uma transação revertida; o lembrete grava por SQL cru e nunca passa pelo publisher; segunda fonte de verdade (fila + tabela) | Não cobre os nove tipos nem é atômico com o evento |
| Enfileirar depois do commit por interceptor do `SaveChanges` | Entrega imediata, sem polling | Interceptor global no `DbContext` compartilhado (acoplamento oculto entre módulos); `ExecuteUpdateAsync` e SQL cru não passam por ele; janela de perda entre commit e enfileiramento; `Id` e transação do `Review` são tratados fora do `SaveChanges` | Complexidade e furos de cobertura sem ganho que o polling de 1 min não dê |
| Fila externa (mensageria gerenciada) | Entrega e retry robustos | Dependência e custo novos em free tier; mais um sistema para operar | Desproporcional ao volume e ao ADR 0005 |
| Digest (agrupar por usuário/janela) | Menos e-mails, menos cota do Resend | Atrasa o aviso (ruim para "vaga confirmada"); exige agrupamento e preferência | Premissa da spec: um e-mail por evento (P-1); revisitar com opt-out |
| Gravar o e-mail do destinatário na `Notification` | Job não consulta o Identity | PII duplicada que sobreviveria à anonimização | Ler no momento do envio por `IUserEmailLookup` |

## Consequências

- **Positivas:** a falha de e-mail nunca desfaz nem bloqueia a ação original (o envio só roda no job); estado de cada envio auditável no banco; sem dependência nova; seguro com mais de um servidor (`SKIP LOCKED` mais guarda de estado); texto e link idênticos aos do feed; PII mínima (endereço só em memória, durante o envio).
- **Negativas e dívidas:**
  - **Latência de até ~1 min** entre o evento e o e-mail (D-2); reduzível depois com um disparo imediato pós-commit sem mudar o contrato.
  - **Hibernação do Render free (ADR 0005, P-4):** dormindo, o job não roda; e-mails e lembretes atrasam (e, passadas 24 h, viram `Skipped` pelo TTL). Mesma pergunta aberta do ADR 0019 (aceitar, ping externo, instância paga).
  - **At-most-once:** órfão após queda vira `Failed` e **não é reenviado**; aceito e documentado.
  - **Sem opt-out nem preferência por tipo ou canal** (não-objetivo da spec; dívida LGPD/UX): o usuário não consegue deixar de receber; o rodapé não tem link de descadastro. **Retenção das colunas de outbox acompanha a da `Notification` (A DEFINIR).**
  - **Cota do Resend A DEFINIR:** um e-mail por evento; uma operação em série gera 1 por usuário (ADR 0019, P-9), não 1 por data.
  - **Sem webhook de entrega/bounce:** `Sent` significa "o Resend aceitou", não "chegou".
  - **Evidência manual:** "e-mail real recebido" (spec §10) é verificação manual do responsável, depois de provisionar o Resend e verificar o domínio `fecha11.app`; os testes automatizados usam o fake.
  - **Registro do recorrente `notification-emails` não é coberto por teste** (só com `StartServer` ligado); o teste prova que não é registrado com o servidor desligado.
  - **Copy dos e-mails** escrita pelo Dev e não conferida contra o `BRAND.md`.
- **Impacto em código, operação e time:** `Notification` ganha cinco colunas e `NotificationEmailStatus`; `Notifications` ganha `NotificationContentResolver`, `NotificationEmailRenderer`, `SendNotificationEmailsJob` e `Infrastructure/EmailSending` (`INotificationEmailSender`, Resend, fake, `NotificationEmailOptions`); contrato novo `IUserEmailLookup` (`Shared/Contracts/Users`), implementado em Identity (`UserEmailLookup`); `Program.cs` (DI, validação de `FRONTEND_URL`, recorrente, endpoints dev); migration `AddNotificationEmailOutbox` (**aplicar em produção antes do deploy**); `VerificationTestFactory` ganha um `FRONTEND_URL` de teste; E2E `web/e2e/notificacoes-email.spec.ts`.

## Decisões vetáveis para o Bruno

Cada uma reverte mudando só código (exceto opt-out e retenção, que são decisões novas); nenhuma exige pendência bloqueante (`RULES.md` §8: migration aditiva, sem dado destrutivo, sem credencial nova).

1. **D-1: outbox na `Notification` + job de 1 min**, em vez de job por e-mail.
2. **D-2: primeira entrega pode atrasar até ~1 min.**
3. **D-3: at-most-once; órfão após 15 min vira `Failed`, sem reenvio.**
4. **P-1: um e-mail por evento, sem digest.**
5. **P-2: sem opt-out nesta spec** (dívida LGPD/UX).
6. **P-3: sem backfill; linhas legadas `None`.**
7. **P-4: hibernação do Render atrasa e-mails e lembretes** (aceitar, ping externo ou instância paga).
8. **P-5: remetente `Fecha11 <notificacoes@fecha11.app>`**, domínio ainda a verificar no Resend.
9. **Política de retry (espera de 1 e 5 min entre as 3 tentativas), TTL de 24 h e órfão de 15 min** escolhidos pelo Dev/Advisor; ajustáveis por configuração (TTL e lote) ou código.
10. **Copy** dos e-mails não conferida contra o `BRAND.md`.
