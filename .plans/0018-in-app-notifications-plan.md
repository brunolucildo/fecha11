# Plano — In-app Notifications

- **Status:** concluído — mesclado na `main` (PR #24); histórico anterior: em implementação (código e testes concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados; PR a abrir). Advisor do plano: APROVADO COM AJUSTES; ajustes incorporados em "Revisão do Advisor", que prevalece sobre o texto acima quando divergir
- **Slug:** in-app-notifications
- **Spec:** `.specs/0018-in-app-notifications.md`
- **Data:** 2026-12-11
- **Branch:** `feat/0018-in-app-notifications`, criada de `feat/0017-match-waitlist` (2d26c5f; PRs #22 e #23 ainda abertos — PRs encadeados). O PR terá base `feat/0017-match-waitlist` até o #23 ser mesclado (e assim em cadeia).
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como nas specs 0010–0017.

## Contexto

Levantamento do código (2026-12-11):

- `src/Modules/Notifications` é um **stub vazio** (só `AddNotificationsModule` já chamado em `Program.cs:413`); não existe contrato de eventos, mediator nem `Publish`. O mecanismo cross-módulo do projeto é "interface em `src/Shared/Contracts/**` + implementação no módulo dono + `AddScoped`"; o melhor análogo é `IOrganizerReservationInitializer.Add` (adiciona ao `DbContext` compartilhado **sem salvar**; quem chama grava na mesma transação).
- **Hangfire já está em uso** (`Program.cs:183-200`, storage PostgreSQL, `Hangfire:StartServer` desligado nos testes), só com jobs de e-mail "fire-and-forget"; **não há job recorrente** nem dashboard. Jobs exigem `AddScoped<Job>()` explícito.
- Gatilhos: 6 em Reservations (`RequestReservationUseCase`, `ReviewReservationUseCase`, sob lock, `ReviewReservation` usa `ExecuteUpdateAsync` sem `SaveChanges`) e 6 use cases em Matches (editar/cancelar partida/ocorrência/série). **Não existe contrato Shared que liste destinatários** de uma ocorrência (só "há confirmado além do organizador?").
- Por causa do congelamento da 0006 R8, "partida atualizada" para confirmados na prática só ocorre em `description`, `additionalInstructions` e `totalCapacity`.
- Front: **sem cabeçalho/nav global** (cada página tem seu `<main>`); sem popover/badge/polling; Radix (`radix-ui`) já instalado; rewrite `/api/v1/me/:path*` já cobre os novos endpoints.
- `.docs/DATA.md`: retenção de notificações **A DEFINIR (não bloqueante, dono Bruno)**; LGPD: usuários são anonimizados, nunca apagados.

## Objetivo

Criar o canal in-app: entidade `Notification`, contrato público desacoplado para `Matches`/`Reservations` publicarem os 8 eventos, feed com sino e contagem de não lidas, marcar como lida (uma/todas) e job Hangfire recorrente idempotente para o lembrete de partida — sem acoplar módulos e sem alterar a lógica de negócio das specs anteriores.

## Não-objetivos

E-mail (0019), push (0020), preferências por tipo/canal, tempo real por websocket, expurgo/retenção (A DEFINIR), reagendar lembrete quando a partida muda, notificar quem está na lista de espera em cancelamento (não está na spec), "partida atualizada" por mudança de capacidade.

## Usuários e permissões

Usuário autenticado com e-mail verificado (`Policies.EmailVerified`); `userId` sempre do claim; nenhum endpoint aceita `userId`. Cada usuário só vê/marca as próprias (R11): notificação de outro → `404` (não vaza existência).

## Requisitos e regras desta implementação

**Modelo (migration aditiva `AddNotifications`, sem backfill, sem dado destrutivo):** `Notifications(Id uuid, UserId uuid FK→AspNetUsers Restrict, Type varchar(64), PayloadJson jsonb, DedupeKey varchar(128) null, ReadAt timestamptz null, CreatedAt timestamptz)`; `Type` é **string livre** (extensível p/ 0019/0020/0023; sem enum fechado). Índices: `(UserId, CreatedAt DESC, Id DESC)` (feed), parcial `(UserId) WHERE ReadAt IS NULL` (contagem), único parcial `(UserId, Type, DedupeKey) WHERE DedupeKey IS NOT NULL` (idempotência). FK só em `CrossModuleRelationships.cs`. `Down` apenas remove a tabela criada por esta migration.

**PII e texto (decisão de privacidade):** o banco guarda **ids e dados não pessoais** no payload (`matchId`, `occurrenceId`, `matchName`, `startsAt`, `actorUserId`, `reservationId`, contagens); o **texto e o link são renderizados na leitura** (back, pt-BR) a partir do payload, resolvendo nomes por `IUserDisplayNameLookup` e dados da ocorrência por `IOccurrenceSummaryLookup` em lote. Assim nenhum nome de terceiro é congelado no banco (anonimização LGPD continua valendo) e o texto pode evoluir sem migration. Se a ocorrência/usuário sumir ou for anonimizado, usa fallbacks ("Participante", "uma partida").

**Contrato público (`Shared/Contracts/Notifications`):** `INotificationPublisher.Publish(NotificationRequest)` — **síncrono, só adiciona ao `DbContext` compartilhado sem salvar** (padrão `IOrganizerReservationInitializer`), com `NotificationRequest(string Type, Guid RecipientUserId, Guid? ActorUserId, Guid? MatchId, Guid? OccurrenceId, IReadOnlyDictionary<string,string>? Data, string? DedupeKey)`; constantes de tipos em `NotificationTypes` (strings, não enum): `ReservationRequested`, `ReservationApproved`, `ReservationRejected`, `ReservationCancelledByParticipant`, `ReservationRemoved`, `MatchUpdated`, `MatchCancelled`, `MatchReminder`, `WaitlistInvited`. `Publish` ignora destinatário == ator (exceto quando o chamador marca explicitamente `AllowSelf`, usado só no R2 automático) e deduplica dentro do mesmo `SaveChanges`.

**Contratos novos de leitura:** (a) Reservations: `IOccurrenceRecipientsLookup.GetRecipientsAsync(occurrenceIds, statuses, excludeUserId?)` → `(occurrenceId, userId, status)` em lote, sem tracking (organizador excluído pelo chamador via `excludeUserId`); (b) Matches: `IOccurrenceScheduleLookup.GetStartingBetweenAsync(fromUtc, toUtc)` → ocorrências `Active` de partida `Active` na janela, para o job (Notifications só referencia Shared).

**Gatilhos (publicados na MESMA transação, depois de todas as checagens/transição bem-sucedida, nunca em idempotência/rollback/dryRun; antes de `CommitAsync`; nomes/dados pré-resolvidos fora do lock quando necessário — a notificação só leva ids/`matchName`):**

| Req | Onde | Destinatário | Observação |
|---|---|---|---|
| R1 | `RequestReservationUseCase` (`Pending`) | organizador da partida | link `/matches/{id}?occurrenceId=…#pedidos` |
| R2 | `RequestReservationUseCase` (`Confirmed` automático) e `ReviewReservation` `Approve` | solicitante | no automático o destinatário é o ator (exceção explícita da spec; publicado com `ActorUserId = null`) |
| R3 | `Reject` | solicitante | |
| R4 | `Cancel` pelo dono de reserva `Confirmed` | organizador (só se o dono ≠ organizador) | cancelar `Pending` NÃO notifica (spec fala em "confirmada") — P-2 |
| R4 | `Remove` | participante removido | |
| R5 | `UpdateMatch`/`UpdateOccurrence`/`UpdateSeries` quando `description` ou `additionalInstructions` mudam de fato | confirmados exceto o organizador | capacidade NÃO notifica (ruído) — P-3; série: 1 por usuário por operação; `dryRun` nunca |
| R6 | `CancelMatch`/`CancelOccurrence`/`CancelSeries` só com mudança real de estado (`wasActive`) | confirmados + pendentes exceto o organizador | `Waitlisted` não recebe — P-4; série: 1 por usuário por operação com a contagem de datas |
| R7 | job recorrente | reservas `Confirmed` (inclui o organizador) | ver abaixo |
| R8 | `Invite` | convidado | |

Falha do `INSERT` da notificação reverte a operação de negócio (transação única; improvável: FK de `UserId` válido por construção) — **aceito e documentado** (P-5), pelo ganho de atomicidade (sem notificação fantasma, sem perda silenciosa). `ReviewReservation`: como a transição usa `ExecuteUpdateAsync`, chamar `SaveChangesAsync` (só linhas de `Notification` rastreadas) imediatamente antes do `CommitAsync`. `CancelOccurrence`: guardar `wasActive` antes de setar o status (hoje a 2ª chamada reexecutaria o gatilho).

**Lembrete (R7):** `SendMatchRemindersJob` (`[AutomaticRetry(Attempts=3)]`, `AddScoped` explícito) registrado como **recorrente** (`IRecurringJobManager.AddOrUpdate`, a cada 10 min, id `match-reminders`) só quando `Hangfire:StartServer` está ligado; janela `now < StartsAt <= now + 3h` (antecedência configurável `Notifications:ReminderLeadHours`, padrão 3 — premissa da spec); destinatários `Confirmed` da ocorrência via contrato; **idempotência no banco**: `Type='MatchReminder'`, `DedupeKey=occurrenceId`, `INSERT … ON CONFLICT DO NOTHING` pelo índice único parcial (seguro com dois servidores e retries; partida criada com menos de 3h também recebe uma vez). Sem lock de ocorrência (pior caso: lembrete extra a quem cancelou entre a leitura e o commit — tolerável, documentado). `TimeProvider` injetado (teste determinístico). Sem dashboard.

**Endpoints (`api/v1/me/notifications`, `[Authorize(Policy=EmailVerified)]`, sem rate limit como os demais `/me/*`):** `GET ?page&pageSize` (padrão 20, máx 50, `hasNextPage` por `pageSize+1`, sem `totalCount`) → `{ items:[{id, type, text, link, createdAt, isRead}], unreadCount, page, pageSize, hasNextPage }`; `GET /unread-count` → `{ unreadCount }` (leve, para polling); `POST /{id}/read` (idempotente; de outro usuário/inexistente → 404); `POST /read-all` (marca só as do claim). Link renderizado sempre relativo (`/matches/{id}?occurrenceId=…`, `…#pedidos` no R1).

**Front:** `NotificationBell` (somente autenticado) com contagem textual e `aria-label` ("Notificações, N não lidas"), popover (Radix) com o feed (estados carregando/vazio "Nenhuma notificação ainda"/erro com retry, "Marcar todas como lidas", "Carregar mais"), clicar leva ao link e marca como lida (falha ao marcar mostra erro e mantém o estado), polling a cada 60 s + ao voltar o foco da aba (`visibilitychange`), cleanup; página `/notificacoes` com o mesmo feed (acessível/mobile; protegida no `proxy.ts`). Como não há cabeçalho global, o sino entra no cabeçalho de `/explorar`, `/perfil`, `/minhas-partidas`, `/matches/[id]` e `/partidas/criar` (junto aos links existentes), sem criar layout global (evita regressão visual/E2E; dívida registrada).

## Contratos de dados

Migration `AddNotifications` (aditiva); novos contratos Shared (`INotificationPublisher`, `NotificationRequest`, `NotificationTypes`, `IOccurrenceRecipientsLookup`, `IOccurrenceScheduleLookup`); módulo Notifications ganha referências EF/Hangfire/ASP.NET; `AddApplicationPart` e `ApplyConfigurationsFromAssembly` do módulo (esquecê-los falha em silêncio: 404/tabela sem mapeamento — testar).

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Publicar na mesma transação (atomicidade) em vez de depois do commit | decidido (recomendação do levantamento) | ADR 0008 item 4 manda trabalho assíncrono depois do commit (e-mail, 0019 seguirá isso); o feed exige consistência |
| P-1: texto/link renderizados na leitura; banco guarda só ids/dados não pessoais | premissa não confirmada, vetável | Evita congelar PII de terceiros (LGPD/anonimização); spec fala em "texto" na entidade |
| P-2: cancelar reserva `Pending` não notifica o organizador | premissa não confirmada, vetável | Spec R4 fala em "reserva confirmada" |
| P-3: "partida atualizada" só para `description`/`additionalInstructions` (capacidade não notifica) | premissa não confirmada, vetável | Único conjunto editável com confirmados (0006 R8); capacidade é ruído |
| P-4: cancelamento notifica confirmados + pendentes (não `Waitlisted`), exceto o organizador | premissa não confirmada, vetável | Spec R6; lista de espera não citada |
| P-5: falha do insert da notificação reverte a operação de negócio | premissa não confirmada, vetável | Improvável; alternativa (savepoint/best-effort) é mais complexa |
| P-6: lembrete a cada 10 min, janela até 3 h, destinatários `Confirmed` incluindo o organizador; configurável | premissa da spec (3 h) | |
| P-7: sem preferências, sem expurgo; retenção A DEFINIR (dívida) | não-objetivo / dívida | DATA.md já marca A DEFINIR |
| P-8: sino só em páginas existentes + `/notificacoes`; sem header global | premissa não confirmada, vetável | Header global exigiria redesign (DESIGN.md) |
| P-9: série (R5/R6) gera 1 notificação por usuário por operação | premissa não confirmada, vetável | Evita até 52 × participantes |
| Sem tempo real (polling 60 s + foco) | premissa da spec | |

## Abordagem

1. Fundação: módulo Notifications (projeto, entidade, configuração, migration, publisher, endpoints, renderização), registros no host.
2. Gatilhos de Reservations (R1–R4, R8) + contrato de destinatários.
3. Gatilhos de Matches (R5, R6) + contrato/job de lembrete (R7).
4. Front (sino, feed, página).
5. Docs, ADR 0019, mapa P1, revisão do Advisor.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: módulo Notifications, migration, publisher, endpoints, renderização | R9–R11 | Integração: feed paginado/ordem, `unreadCount`, `read`/`read-all`, isolamento (404 de outro usuário, `read-all` só do claim), 401/403, texto/link por tipo com nomes resolvidos e fallbacks (usuário anonimizado, ocorrência ausente), JSON sem PII/ids de terceiros, `Publish` sem DedupeKey (dedupe só em memória), `Publish` ignora ator, `AddApplicationPart`/mapeamento (DI e rota respondem) | concluída — back verificado: 850 testes verdes (55 casos (54 métodos) em Notifications/: API, gatilhos de Reservations e de Matches, lembrete), 2 execuções do Tester + 1 minha, format só 5 WHITESPACE pré-existentes, banco vazio |
| 2 | Back: gatilhos de Reservations (R1–R4, R8) + `IOccurrenceRecipientsLookup` | R1–R4, R8 | Integração por evento: destinatário/tipo/dados certos; automático (R2, `ActorUserId = null`) vs manual (R1); cancelar Confirmed vs Pending; organizador cancelando a própria reserva não se auto-notifica; remover; convidar; **nada** em idempotência/rollback/422/`occurrence-full`; atomicidade (falha injetada no insert da notificação reverte a operação); concorrência (duas aprovações pela última vaga → 1 notificação de aprovada); regressão 0010/0011/0017 | concluída — back verificado: 850 testes verdes (55 casos (54 métodos) em Notifications/: API, gatilhos de Reservations e de Matches, lembrete), 2 execuções do Tester + 1 minha, format só 5 WHITESPACE pré-existentes, banco vazio |
| 3a | Back: gatilhos de Matches R5 e R6 | R5, R6 | Integração: R5 só com mudança real de `description`/`additionalInstructions` e confirmados ≠ organizador, série 1 por usuário, `dryRun` nunca, `UpdateOccurrence` nunca; R6 partida/ocorrência/série com confirmados+pendentes, só com mudança real (2ª chamada idempotente não duplica), só se `StartsAt > now`, `Waitlisted` não recebe | concluída — back verificado: 850 testes verdes (55 casos (54 métodos) em Notifications/: API, gatilhos de Reservations e de Matches, lembrete), 2 execuções do Tester + 1 minha, format só 5 WHITESPACE pré-existentes, banco vazio |
| 3b | Back: job de lembrete (R7) + Hangfire | R7 | `ExecuteAsync` duas vezes não duplica (`ON CONFLICT`), janela 3 h com `TimeProvider` fixo, inclui organizador, ignora canceladas/passadas, resolve pelo container (DI), recorrente só com `StartServer`, logs | concluída — back verificado: 850 testes verdes (55 casos (54 métodos) em Notifications/: API, gatilhos de Reservations e de Matches, lembrete), 2 execuções do Tester + 1 minha, format só 5 WHITESPACE pré-existentes, banco vazio |
| 4 | Front: sino, popover, `/notificacoes`, polling/foco | R9, R10 (UI) | Vitest (estados, contagem, marcar lida, erro mantém estado, "marcar todas", polling/foco, a11y); E2E Playwright: aprovar reserva gera notificação no sino do solicitante, abrir leva à partida e vira lida, marcar todas, isolamento | concluída — Vitest 669 verdes (44 arquivos; 3 execuções seguidas), lint+tsc+build+prettier ok; E2E 17 arquivos passando um a um (69 testes, inclui `notifications` 5/5: pediu vaga, aprovação, marcar todas, isolamento, anônimo); back final 852 verdes (2 execuções do Tester + 1 minha) (o orquestrador preenche as contagens) |
| 5 | Docs + ADR 0019 + mapa P1 + revisão do Advisor | — | revisão final do Advisor; gates completos | concluída (documentação): ADR `.adrs/0019-notificacoes-in-app-contrato-e-publicacao-transacional.md` (`proposto`) e `.adrs/README.md`; `.docs/{API,DATA,ARCHITECTURE,SECURITY,OBSERVABILITY,INTEGRATIONS,INFRASTRUCTURE,QA,TESTING,DESIGN_SYSTEM,BUSINESS}.md` (dívidas "sem notificação" de `QA.md` das specs 0014 e 0017 atualizadas); `.plans/p1-mvp-completion-breakdown.md`; `.specs/0018-in-app-notifications.md`. Revisão final: APROVADO COM AJUSTES, aplicados |

## Arquivos previstos

`src/Modules/Notifications/**` (csproj, Domain/Notification, Infrastructure/NotificationConfiguration, Application/{NotificationPublisher,ListNotificationsUseCase,...,SendMatchRemindersJob,NotificationRenderer}, Presentation/Controllers/MyNotificationsController, `NotificationsModuleExtensions`); `src/Shared/Contracts/Notifications/*`, `Shared/Contracts/Reservations/IOccurrenceRecipientsLookup.cs`, `Shared/Contracts/Matches/IOccurrenceScheduleLookup.cs`; `src/Api/Program.cs` (`AddApplicationPart`, recorrente), `Fecha11DbContext.cs`, `CrossModuleRelationships.cs`, `Migrations/*AddNotifications*`; use cases de Reservations e Matches (chamadas ao publisher); testes em `src/Tests/Fecha11.Api.Tests/Notifications/` e vizinhos; `web/components/notification-bell.tsx`, `web/app/notificacoes/*`, headers das páginas, `web/proxy.ts`, `web/tests`, `web/e2e`; `.docs/{API,DATA,ARCHITECTURE,SECURITY,OBSERVABILITY,INTEGRATIONS,QA,TESTING,DESIGN_SYSTEM}.md`, `.adrs/0019-*.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0018-*.md`.

## Testes

Integração com Postgres real em banco vazio dedicado (`fecha11_test0008`, nunca `fecha11_dev`; se a 5432 estiver ocupada, Postgres temporário na 5440 + `ConnectionStrings__Fecha11Db` e `FECHA11_TEST_DB_CONNECTION`; **aplicar a nova migration** nesse banco); `TimeProvider` fixo para o job; Vitest; Playwright por arquivo (flake de `confirmar-email` documentado). Testers rodam comandos em primeiro plano e não deixam processos pendurados. Regressão obrigatória: reservas (0010/0011/0017), edição/cancelamento (0013/0014), `/me/*`, detalhes.

## Riscos e rollback

- Toca vários use cases sob lock (ADR 0014): a notificação é só um insert na mesma transação, sem leitura nova rastreada antes do lock; nomes são resolvidos na leitura, não no gatilho.
- Migration aditiva: rollback = reverter commit + `dotnet ef database update <anterior>` (só remove a tabela nova); em produção a migration é manual (INFRASTRUCTURE.md), anotar na ordem de deploy (código antes da migration → 500 nas ações que publicam).
- Falha do job de lembrete não afeta ações do usuário (Hangfire retry; idempotência por índice único).
- Retenção indefinida de notificações (A DEFINIR) e sem expurgo: dívida.

## Critério de pronto

Acceptance Criteria da spec §6 atendidos e testados; regressões verdes; ADR 0019 `proposto`; docs atualizados (inclusive dívidas "sem notificação" de `QA.md`); revisão final do Advisor; PR aberto (sem merge).

## Perguntas abertas

Nenhuma bloqueante (RULES §8) a princípio: migration aditiva, sem dado destrutivo; dados pessoais minimizados (ids no banco, nomes só na leitura); retenção A DEFINIR já classificada como não bloqueante em `DATA.md`. A validar pelo Advisor: se a nova tabela com `UserId`+payload exige decisão de retenção antes (RULES §8/LGPD), e P-1/P-5.

## Revisão do Advisor (2026-12-11) — APROVADO COM AJUSTES, incorporados (prevalece sobre o texto acima)

Sem pendência bloqueante (RULES §8): retenção de notificações já é "A DEFINIR, não bloqueante" em `DATA.md:99/158`; a minimização (ids no banco, nomes só na leitura) mantém a anonimização; adicionar em `DATA.md` que, na futura exclusão de conta, as notificações do próprio titular podem ser apagadas. P-1 diverge da letra da spec (texto/link como colunas): registrar o desvio no ADR 0019 e na tabela de refinamento da spec.

- **A1:** payload SEM `matchName` (texto livre do organizador, pode conter dado pessoal; `OccurrenceInfo` nem o tem): só ids e fatos não recuperáveis depois (contagem de datas da série, campos alterados no R5). O nome vem da leitura via `IOccurrenceSummaryLookup`. Remover do plano "nomes/dados pré-resolvidos fora do lock" (não é preciso).
- **A2 (dedupe):** violação 23505 dentro de transação do Postgres aborta a transação inteira. `Publish` síncrono **não aceita `DedupeKey`** (removido do `NotificationRequest`; dedupe "no mesmo SaveChanges" só em memória). O lembrete grava por SQL cru em autocommit, um comando por ocorrência: `INSERT INTO "Notifications"(...) SELECT ... FROM unnest(@userIds::uuid[]) ... ON CONFLICT ("UserId","Type","DedupeKey") WHERE "DedupeKey" IS NOT NULL DO NOTHING` (o `WHERE` repete o predicado do índice parcial; payload `::jsonb`). Nenhum gatilho de negócio usa `DedupeKey`.
- **A3:** sem `AllowSelf`: no R2 automático passar `ActorUserId = null` (quem confirma é o sistema); a regra "ignora destinatário == ator" continua valendo.
- **A4:** notificações de série (R5/R6) levam no payload uma ocorrência representante (a primeira afetada) para resolver nome/data; link `/matches/{matchId}` sem `occurrenceId`.
- **P-3 explícito:** `UpdateOccurrence` **nunca** dispara R5 (com confirmados só a capacidade muda, que não notifica); R5 só nasce em `UpdateMatch` e `UpdateSeries` quando `Description`/`AdditionalInstructions` mudam de fato (capturar valores antigos ANTES de `ApplyMatchFields`; null/vazio/só espaços equivalentes); `dryRun` nunca chama `Publish`; série: destinatários = `Confirmed` das `evaluation.FutureOccurrences`, 1 por usuário. Vai como pergunta no PR.
- **P-10 (nova, vetável):** cancelar partida/ocorrência/série só notifica se `StartsAt > now` (cancelar jogo já realizado não notifica).
- **Publicação:** `RequestReservation`: `Publish` ANTES do `SaveChangesAsync` existente (mesmo lote; o `catch` do índice único filtra pelo nome do índice, não captura o de Notification; `ChangeTracker.Clear()` do catch descarta a notificação); `ReviewReservation`: só depois de `affected == 1` e do `ReleaseAsync`, `SaveChangesAsync` imediatamente antes do `CommitAsync` (só linhas de Notification rastreadas); destinatários lidos sob o lock (exatos pelo lock em lote da 0014); `CancelOccurrence`: `wasActive` antes de setar o status; `CancelMatch`: o `if` existente já é o `wasActive`; série: `AddRange` em um único `SaveChanges`.
- **Contratos:** `IOccurrenceRecipientsLookup` retorna `OccurrenceRecipient(Guid OccurrenceId, Guid UserId, ActiveReservationStatus Status)` reutilizando o enum existente (sem enum novo; doc: AsNoTracking, chamar sob o lock quando a decisão exigir); `IOccurrenceScheduleLookup.GetStartingBetweenAsync` → `(OccurrenceId, MatchId, StartsAt)`. Notifications referencia só Shared; csproj com EF Core, Relational, Hangfire.Core 1.8.25 (mesma do Identity), FrameworkReference AspNetCore; `TryAddSingleton(TimeProvider.System)`; `AddApplicationPart` e `ApplyConfigurationsFromAssembly` (testar que a rota responde e a tabela mapeia).
- **A5 (hibernação):** o Render free hiberna (ADR 0005) e dormindo o job não roda; registrar em riscos e em `INFRASTRUCTURE.md`; pergunta não bloqueante no PR (aceitar agora; ping externo a cada 10 min ao provisionar; ou instância paga).
- **A6 (limpeza dos testes):** `RegistrationTestCleanup.DeleteUsersAsync` (`src/Tests/Fecha11.Api.Tests/Identity/RegistrationTestSupport.cs:102-108`) apaga usuários; com a FK `Restrict` toda a regressão quebraria na limpeza: apagar as `Notifications` dos usuários antes, já na fatia 1 (manter `Restrict`).
- **Teste de atomicidade:** `INotificationPublisher` de teste que adiciona notificação com `UserId` inexistente (FK 23503): 500, reserva e `ConfirmedCount` intactos.
- **A7 (deploy/rollback):** a migration vai para produção ANTES do merge (deploy do código automático; código antes da migration → 500 em reservar/aprovar/cancelar); o `Down` apaga notificações reais (só com confirmação, RULES §7); rollback preferido = reverter o código e manter a tabela; remover o recorrente `match-reminders` do storage do Hangfire após reverter. Documentar em `INFRASTRUCTURE.md`.
- **Front:** sino em `/matches/[id]` agrupado com "Compartilhar" (`right-4 top-4 flex gap-2`, mesmo estilo `size-11`), só autenticado; polling não consulta com `document.hidden` e refaz no `visibilitychange`; badge "99+"; parar o polling em 401/403 persistentes; clique: `POST read` e, se ok, navega (se falhar, erro, mantém não lida, não navega); link só aceito se começar com `/`; `/notificacoes` em `PROTECTED_ROUTE_PREFIXES` e no `matcher` do `web/proxy.ts`; "Carregar mais" remove duplicados por `id` (paginação por offset, ADR 0011); E2E recarrega a página em vez de esperar 60 s; P-8 como dívida de design.
- **Endpoints:** `{id:guid}`; `POST read` idempotente `204`; 404 para outro usuário/inexistente; `read-all` por `ExecuteUpdate WHERE UserId = claim AND ReadAt IS NULL`.
- **0019:** registrar no ADR 0019 que a linha de `Notification` é a fonte única dos eventos (e-mail depois do commit por job enfileirado com `notificationId`/outbox aditivo; montador de texto reaproveitável por canal). Não implementar agora.
- **Logs:** o job loga início/fim/falha com contagens e ids (OBSERVABILITY.md:30), sem PII.
- **Docs extras:** `ARCHITECTURE.md:14`, `BUSINESS.md:45`, `QA.md:172/196` (dívidas "sem notificação"), `INFRASTRUCTURE.md`.
