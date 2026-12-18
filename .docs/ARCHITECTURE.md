# Arquitetura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — specs `0001`–`0029` mescladas na `main` (assinatura do organizador desligada em produção até existir adaptador real de pagamento); módulos Identity, Users, Matches, Reservations, Notifications, Media, Reviews, Achievements, Groups, Chat, Messages, Subscriptions e Shared (Administration e Discovery ainda são stubs vazios)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de autenticação atualizada em 2026-12-06 após a implementação da spec 0003; dívida de NetTopologySuite e ADR 0010 adicionados em 2026-12-06 após a implementação da spec 0006; listagem de partidas (spec 0007) e ADR 0011 adicionados em 2026-12-07; descoberta por localização/filtros (spec 0008) adicionada e módulo `/Discovery` removido da árvore-alvo em 2026-12-07, por estar inconsistente com o restante deste documento e com a implementação real; detalhes da partida (spec 0009) e ADR 0012 adicionados em 2026-12-07) · sincronização de status em 2026-12-13 (specs 0001–0029), ainda sem revisão formal de Bruno

## Visão em uma frase

Monólito modular (ASP.NET Core + Next.js) organizado por módulo de negócio, com PostgreSQL+PostGIS como fonte de verdade, pensado para rodar inteiramente em free tiers até o produto validar tração.

## Escopo do alvo

A fundação do projeto (spec `0001-project-foundation`: scaffold de `/web` e `/src`, health-check, CI, hooks de pre-commit) já está implementada, assim como o módulo Identity (cadastro e verificação de e-mail, spec `0002`; login, sessão JWT + refresh rotativo e rotas protegidas, spec `0003`), o módulo Users (perfil e preferências esportivas, spec `0005`) e o módulo Matches (criação, edição e cancelamento de partida com uma única ocorrência, geocodificação via Google Maps, spec `0006`; listagem paginada de ocorrências futuras e ativas, `GET /api/v1/matches`, tela `/explorar`, spec `0007`; descoberta por localização do dispositivo/busca manual, raio, distância via PostGIS e filtros/ordenações combináveis, spec `0008` — ver "Estrutura de pastas e limites entre módulos" abaixo sobre por que isso vive dentro de Matches, não num módulo `Discovery` separado). O módulo Reservations também já existe (solicitação de reserva com aprovação automática/manual e trava transacional de capacidade, spec `0010`; ver "Módulo Reservations (spec 0010)" abaixo; aprovação manual, rejeição, cancelamento pelo participante, remoção pelo organizador e lista de solicitações, spec `0011`, ADR 0014; lista de espera como status `Waitlisted` de `MatchReservation`, spec `0017`, ADR 0018; notificações in-app, módulo Notifications: entidade `Notification`, contrato `INotificationPublisher`, feed com sino e lembrete por job recorrente, spec `0018`, ADR 0019; e o canal e-mail, spec `0019`, ADR 0020: outbox na `Notification` + job recorrente + Resend). **O restante deste documento — demais módulos (Media, Administration) e o restante do módulo Matches — continua sendo o alvo** que as specs e planos seguintes devem seguir.

## Stack

| Camada | Escolha | Versão | Papel |
|---|---|---|---|
| Front-end | Next.js + React + TypeScript + Tailwind CSS + shadcn/ui | Next.js 16.5.0, React 19.3.1, TypeScript ^5, Tailwind CSS 4.3.3 — confirmado em `web/package.json` (Fatia 1) | UI web responsiva + PWA |
| Back-end | ASP.NET Core + C# + Entity Framework Core | .NET 10 LTS, SDK `10.0.404` (fixado em `global.json`, Fatia 2); EF Core/Npgsql 10.0.0 (`Npgsql.EntityFrameworkCore.PostgreSQL`, confirmado em `src/Api/Fecha11.Api.csproj`) | API REST, regras de negócio, acesso a dados |
| Banco | PostgreSQL + PostGIS | `postgis/postgis:17-3.5` (Postgres 17 + PostGIS 3.5) em desenvolvimento local via Docker (Fatia 2); versão gerenciada pelo Supabase em produção ainda A DEFINIR no provisionamento — dono: Bruno | Fonte de verdade; PostGIS para busca geográfica (ADR 0001) |
| Autenticação | ASP.NET Core Identity + JWT Bearer (access token) + refresh token rotativo | — | E-mail/senha com verificação obrigatória (ADR 0002); sessão via JWT de 15 min em memória + refresh opaco de 30 dias em cookie `httpOnly`/`SameSite=Lax`, atravessando front/back como mesma origem via rewrite do Next.js (spec 0003, ADR 0009); sem login social no MVP |
| Jobs em background | Hangfire, com PostgreSQL como storage | — | Lembretes de partida, e-mails assíncronos, futura promoção de lista de espera |
| Hospedagem | Vercel (front) + Render free tier (back) + Supabase (Postgres + Storage) | — | Escolhido por restrição de orçamento zero (ADR 0005) |
| E-mail transacional | Resend | — | Verificação de e-mail, recuperação de senha, notificações |
| Testes back-end | xUnit + testes de integração | xUnit 2.9.3 — confirmado em `src/Tests/Fecha11.Api.Tests/Fecha11.Api.Tests.csproj` (Fatia 2/3) | Regras de negócio críticas |
| Testes front-end | Vitest | 5.1.2 — confirmado em `web/package.json` (Fatia 1) | Unitário/componente |
| Mapa (navegador) | MapLibre GL JS + supercluster, tiles OpenStreetMap sem chave | ⚠ versões a confirmar no `web/package.json` quando a spec `0016-interactive-map` for implementada | Visualização em mapa de `/explorar` (ADR 0021); o Google Maps fica só no back-end |
| Testes E2E | Playwright | 1.65.2 (`@playwright/test`) — confirmado em `web/package.json` (Fatia 3) | Jornadas críticas (regra fixa do fluxo) |
| Verificação de arquitetura | NetArchTest | ⚠ A DEFINIR: ainda não implementado (não há gate de arquitetura no código nem no CI) — dono: Bruno, quando houver código suficiente para auditar | Gate automático da regra de dependência entre módulos |
| Documentação de API | OpenAPI/Swagger | — | Contrato publicado da API REST |

## Estrutura de pastas e limites entre módulos

```
/web                      → Next.js (front-end)
/src
  /Modules
    /Identity             → autenticação, verificação de e-mail, sessão
    /Users                → perfil, preferências esportivas
    /Matches               → partidas, ocorrências, categorias, níveis de competição, descoberta/listagem/filtros/ordenação/geolocalização (busca, raio, distância via PostGIS)
    /Reservations          → reservas, aprovação manual/automática, capacidade, lista de espera (implementado até aqui: solicitar reserva e trava de capacidade, spec 0010; aprovar, rejeitar, cancelar, remover e listar solicitações, spec 0011; entrar na lista de espera, convidar e sair, spec 0017; controle manual de pagamento do participante, spec 0028, ADR 0032: coluna `PaymentStatus` em `MatchReservation`, `SetPaymentStatusUseCase` sob a trava da ocorrência e `GetPaymentSummaryUseCase`; `OccurrenceInfo` ganhou `IsFree`, `PricePerParticipant` e `IsCancelled`, e `MyReservationInfo` ganhou `PaymentStatus`) Estatísticas de jogador (implementado, spec 0022, ADR 0026): `PlayerStatisticsUseCase` calcula na leitura, sem persistência, com `IPlayerStatisticsSource` (Matches) e `IUserExistenceLookup` (Identity).
    /Notifications          → in-app (implementado, spec 0018: entidade, publisher transacional, feed, lembrete recorrente) e e-mail (implementado, spec 0019: outbox na própria `Notification` + job recorrente `SendNotificationEmailsJob` + Resend)
    /Reviews               → avaliações do organizador (implementado, spec 0021, ADR 0025: nota 1–5 + comentário privado, upsert atômico com janela de 7 dias; média do organizador exposta a Matches por `IOrganizerRatingLookup`)
    /Achievements          → emblemas (implementado, spec 0023, ADR 0027: catálogo fixo em código, tabela `UserBadges`, concessão idempotente ao abrir `GET /api/v1/me/badges`, notificação `BadgeUnlocked`; lê estatísticas por `IPlayerStatisticsReader` e expõe nomes a Notifications por `IBadgeCatalogLookup`)
    /Groups                → grupos de amigos (implementado, spec 0024, ADR 0028; spec 0025, ADR 0029: expõe `IGroupMembersLookup` e `IGroupPeersLookup` para o convite de grupo a uma partida (Reservations) e o filtro "minha turma" (Matches): tabelas `Groups`/`GroupMembers`, convite por e-mail ou nome exato, aceite/recusa, concorrência por lock de linha; resolve usuários por contratos em `Shared` (`IUserIdByEmailLookup`, `IUserIdsByFullNameLookup`, `IUserVerificationLookup`) e expõe o nome a Notifications por `IGroupNameLookup`)
    /Subscriptions         → assinatura do organizador (implementado, spec 0029, ADR 0033: estado local espelhado do gateway `IBillingGateway` — `None` padrão, `Fake` só em Development —, webhook HMAC idempotente, job de reconciliação; expõe `IOrganizerSubscriptionLookup` em `Shared` para o limite de partidas e o destaque em Matches)
    /Chat                  → chat da ocorrência (implementado, spec 0026, ADR 0030: tabelas `ChatMessages`/`ChatReadStates`; acesso por `IOccurrenceSummaryLookup` + `IReservationStatusLookup`; o envio usa a trava da ocorrência (`IOccurrenceSeatGate`) e o aviso agregado `MatchChatMessages` por `INotificationPublisher`; só referencia `Shared`)
    /Messages              → mensagens diretas 1:1 (implementado, spec 0027, ADR 0031: tabelas `Conversations`/`ConversationMessages`/`ConversationReadStates`/`UserBlocks`/`UserReports`; início por contexto compartilhado via `IOccurrenceInfoProvider`, `IGroupMembersLookup` e `IReservationParticipantLookup`; trava por conversa; aviso agregado `DirectMessage` por `INotificationPublisher`, sem e-mail; só referencia `Shared`)
    /Media                 → upload de imagens, integração Google Places
    /Administration         → moderação, denúncias
  /Shared                  → contratos públicos entre módulos (interfaces, eventos de domínio, DTOs compartilhados)
```

**Não existe módulo `Discovery` separado (corrigido, spec 0008):** descoberta/listagem/filtros/ordenação/geolocalização (`GET /api/v1/matches`, `POST /api/v1/matches/search-location`) vivem dentro do módulo `Matches` — `ListMatchesUseCase`/`SearchMatchLocationUseCase`, `src/Modules/Matches/Application` —, que já é dono das entidades `Match`/`MatchOccurrence`/`MatchLocation` que essa funcionalidade precisa ler. Um módulo `Discovery` separado precisaria referenciar essas entidades de outro módulo, violando a regra de dependência entre módulos (ADR 0003/0008, ver abaixo). Uma versão anterior desta árvore listava `/Discovery` como módulo futuro para essa funcionalidade — inconsistente com o próprio parágrafo de "Escopo do alvo" acima, que já descrevia o resultado como parte de Matches; a árvore foi corrigida para refletir a implementação real (spec 0008, 2026-12-07).

Cada pasta em `/Modules` é **vertical**: contém suas próprias camadas Domain/Application/Infrastructure. **Decidido (Fatia 2):** a Presentation (controllers) vive **dentro de cada módulo** (`src/Modules/<Módulo>/Presentation`, como pasta do mesmo `.csproj` do módulo, não um sub-projeto separado); `src/Api` é o host fino que só compõe tudo (`Program.cs`, DI, middleware, Swagger, `DbContext`), sem controllers nem regra de negócio próprios. Ver ADR 0007.

**Exceção registrada (Fatia 3):** endpoints transversais do host — como o health-check (`GET /api/v1/health`) — e o `DbContext` compartilhado atual (`Fecha11DbContext`) vivem em `Fecha11.Api/Infrastructure` e `Fecha11.Api/Presentation/Controllers`, não dentro de um módulo. Isso não contradiz a frase acima ("sem controllers nem regra de negócio próprios"): health-check e `DbContext` do host são infraestrutura transversal do host, não regra de negócio de um módulo específico (ver `DEVELOPMENT.md`). **Decidido (spec `0002`, ADR 0008):** um único `DbContext` (`Fecha11DbContext`, no host) para todo o projeto, não um por módulo — ver `.adrs/0008-identity-e-persistencia-entre-modulos.md` para o raciocínio completo e as alternativas descartadas. O host registra o tipo concreto e também o `DbContext` abstrato do EF Core no container de DI (`services.AddScoped<DbContext>(sp => sp.GetRequiredService<Fecha11DbContext>())`), para que cada módulo possa injetar `DbContext` (nunca `Fecha11DbContext`, que é do host) sem referenciar o assembly de `Fecha11.Api`.

**Regra de dependência entre módulos (decidida, ADR 0003):** um módulo só pode se comunicar com outro através de contratos públicos — interfaces expostas em `/Shared` ou eventos de domínio. A instância do `DbContext` é, por design (ADR 0008), a mesma para todos os módulos — a regra real não é "nenhum módulo toca o `DbContext`", e sim **nenhum módulo referencia o tipo de entidade de outro módulo** (ex.: o módulo Users nunca importa `ApplicationUser`, do módulo Identity): cada módulo só pode usar `Set<T>()`/configurar `IEntityTypeConfiguration<T>` para as próprias entidades. Essa barreira hoje é de compilação (nenhum `ProjectReference` de módulo para módulo, ADR 0007); será reforçada automaticamente por NetArchTest quando esse gate existir (`QA.md`). Qualquer FK que precise cruzar entidades de módulos diferentes é declarada centralmente pelo host (`src/Api/Infrastructure/CrossModuleRelationships.cs`), nunca dentro de um módulo.

### Módulo Reservations (spec 0010, ADR 0013 aceito; spec 0011, ADR 0014 aceito)

`src/Modules/Reservations` deixou de ser esqueleto: `Domain` (`MatchReservation`, `MatchReservationStatus`), `Infrastructure` (`MatchReservationConfiguration`), `Application` (`RequestReservationUseCase`, `ReviewReservationUseCase`, `ListReservationsUseCase`, `ReservationAgeRules`, `ReservationStatusLookup`, `OrganizerReservationInitializer`) e `Presentation` (`ReservationsController`, rota base `/api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`: `POST` solicita; `GET` lista; `POST /{reservationId}/approve|reject|cancel|remove`). `ReviewReservationUseCase` concentra as quatro transições (aprovar, rejeitar, cancelar, remover) e `ListReservationsUseCase` é leitura pura, só para o organizador. O `.csproj` referencia `Microsoft.AspNetCore.App`, EF Core 10.0.0 (`Microsoft.EntityFrameworkCore` e `.Relational`) e `Npgsql` 10.0.0 (para filtrar a violação do índice único), como o Identity. O host registra a configuração do módulo com `ApplyConfigurationsFromAssembly(typeof(MatchReservation).Assembly)` e o controller com `AddApplicationPart` em `Program.cs`.

**Contratos em `/Shared`** (nenhum módulo importa entidade de outro; nenhum contrato expõe tipo de Matches):

| Contrato | Implementado por | Usado por |
|---|---|---|
| `IOccurrenceSeatGate` (`LockOccurrenceAsync`, `TryConsumeAsync` → `SeatGateResult`, `ReleaseAsync` → `bool`, spec 0011) | Matches | Reservations (solicitar, aprovar, cancelar, remover), Matches (`UpdateMatchUseCase`, lock na edição) |
| `IOccurrenceInfoProvider` → `OccurrenceInfo` (ganha `OrganizerId`, uso interno, nunca serializado; a 0017 acrescenta `TotalCapacity` e `ConfirmedCount`, relidos depois do lock por `LockOccurrenceAsync`, para a checagem `seats-available`) | Matches | Reservations |
| `IUserBirthDateLookup` | Users | Reservations (faixa etária) |
| `IReservationStatusLookup` (`GetMyReservationAsync` → `MyReservationInfo`: reserva vigente (`Pending`/`Confirmed` e, desde a spec 0017, `Waitlisted`; o nome do enum segue `ActiveReservationStatus`) com id e status, e último desfecho `Rejected`/`Removed`; substituiu `GetStatusAsync` na spec 0011; `HasConfirmedOtherThanAsync`; **spec 0014:** `GetOccurrencesWithConfirmedOtherThanAsync(IReadOnlyCollection<Guid>, Guid)` → `IReadOnlySet<Guid>`, versão em lote, uma consulta sem tracking, chamada depois do lock) | Reservations | Matches (`GetMatchDetailsUseCase`: `myReservationStatus`/`myReservationId`/`myLastOutcome`/endereço; `UpdateMatchUseCase`/`UpdateOccurrenceUseCase`: congelamento; `UpdateSeriesUseCase`: ocorrências com terceiro confirmado) |
| `IUserDisplayNameLookup` (`GetDisplayNameAsync`; `GetDisplayNamesAsync` em lote, spec 0011) | Users | Matches (nome do organizador), Reservations (`ListReservationsUseCase`: nomes da lista) |
| `IOrganizerReservationInitializer` | Reservations | Matches (`CreateMatchUseCase`) |
| `IOccurrenceSummaryLookup` (`GetAsync(occurrenceIds)` → dicionário `OccurrenceSummary`: partida, nome, categoria, início, cidade/UF, status, capacidade, `ConfirmedCount`, `OrganizerId`; uma consulta por lote; spec 0012) | Matches | Reservations (`ListMyReservationsUseCase`) |
| `IOccurrencePendingCountLookup` (`GetPendingCountsAsync(occurrenceIds)` → contagem de `Pending` por ocorrência; uma consulta agrupada; spec 0012) | Reservations | Matches (`ListMyMatchesUseCase`, só da página e só em `Active`) |

**Fluxo de leitura "Minhas Partidas" (spec 0012, ADR 0015 aceito):** nenhuma entidade cruza a fronteira dos módulos. `GET /me/reservations` (Reservations) lê as reservas do usuário (projeção, teto de 1.000), pede os resumos de ocorrência a Matches por lote via `IOccurrenceSummaryLookup`, classifica, ordena e pagina em memória. `GET /me/matches` (Matches) filtra e pagina no SQL por `OrganizerId` e pede as contagens de pendentes da página a Reservations via `IOccurrencePendingCountLookup`. Leitura pura: sem trava, sem transação, sem migration.

**Trava de capacidade:** contador `MatchOccurrence.ConfirmedCount` + `CHECK` + `UPDATE` condicional atômico dentro de transação, com `FOR NO KEY UPDATE OF o` na linha da ocorrência nos dois modos de aprovação; detalhes, alternativas e riscos em `.adrs/0013-trava-de-capacidade-contador-confirmedcount.md` (status `aceito`). As FKs `MatchReservations → MatchOccurrences` (`Cascade`) e `→ AspNetUsers` (`Restrict`) são declaradas só no host (`CrossModuleRelationships`). O host não usa `EnableRetryOnFailure`; se for ligado, as unidades transacionais (`RequestReservationUseCase`, `UpdateMatchUseCase`, `RegisterUserUseCase`) precisam ir dentro de `CreateExecutionStrategy().ExecuteAsync`.

**Regra da trava (spec 0011, ADR 0014 aceito):** toda escrita em reserva ou contador, e todo dado que entra nessa decisão (status da partida e da ocorrência, `StartsAt`, `TotalCapacity`, `MinAge`/`MaxAge`), exige o lock da ocorrência (`LockOccurrenceAsync` como primeiro passo da transação). Quem trava hoje: `RequestReservationUseCase`, `ReviewReservationUseCase` (inclui as ações `Invite` e `Leave` da lista de espera, spec 0017), `JoinWaitlistUseCase` (spec 0017), `CancelMatchUseCase` e `UpdateMatchUseCase`; **spec 0014 (ADR 0017):** `UpdateOccurrenceUseCase` (trava só a ocorrência alvo, via `LockOccurrenceAsync`) e `CancelOccurrenceUseCase`/`CancelSeriesUseCase`/`UpdateSeriesUseCase`, que travam **todas** as ocorrências da partida num **lock em lote**; `CreateMatchUseCase` só insere linhas novas, invisíveis antes do commit. Nenhuma consulta rastreada de `MatchReservation` antes do lock. As transições de status são `UPDATE` condicional (`WHERE Status = esperado`, exige 1 linha afetada) e `ReleaseAsync` devolve `false` quando não há linha a decrementar, o que desfaz a transação e vira `500` (divergência não é escondida). A lista de espera (0017, ADR 0018) segue a regra: entrar, convidar e sair travam a ocorrência primeiro; como o índice único parcial não cobre `Waitlisted`, a unicidade da espera depende dessa regra. Caminho novo que escreva reserva ou contador deve seguir a mesma regra.

**Lock em lote (spec 0014, ADR 0017):** `MatchOccurrenceLocking.LockMatchOccurrencesAsync(matchId)` (interno de Matches, extensão de `DbContext`; o contrato público `IOccurrenceSeatGate` não mudou): `SELECT o."Id" FROM "MatchOccurrences" o WHERE o."MatchId" = @m ORDER BY o."Id" FOR NO KEY UPDATE`, sem JOIN, como **primeiro** passo da transação; o `UPDATE "Matches"` só depois de todos os locks; caminhos que travam uma só ocorrência (reserva, `UpdateOccurrenceUseCase`) **nunca travam uma segunda**, e as operações em lote adquirem em ordem total por `Id`, então não há ciclo de espera (sem deadlock). Toda operação que pode escrever no `Match` (cancelar ocorrência, cancelar/editar série) usa o lote, para que "Match `Cancelled` quando todas cancelam" seja decidido sobre o conjunto travado. Teto de 52 ocorrências por partida; sem teste dedicado do teto sob lote.

### Módulo Notifications (spec 0018, ADR 0019 aceito)

`src/Modules/Notifications` deixou de ser stub: `Domain` (`Notification`), `Infrastructure` (`NotificationConfiguration`), `Application` (`NotificationPublisher`, `NotificationContentResolver`, `NotificationRenderer`, `NotificationEmailRenderer`, `SendNotificationEmailsJob`, `ListNotificationsUseCase`, `GetUnreadCountUseCase`, `MarkNotificationReadUseCase`, `MarkAllNotificationsReadUseCase`, `SendMatchRemindersJob`) e `Presentation` (`MyNotificationsController`, `api/v1/me/notifications`, e `AddNotificationsModule`). O host registra `AddApplicationPart` e `ApplyConfigurationsFromAssembly` do módulo; o FK `Notifications → AspNetUsers` (`Restrict`) fica só em `CrossModuleRelationships`. O csproj referencia só `Shared`, EF Core/Relational, Hangfire.Core e o framework ASP.NET Core (nenhum outro módulo).

| Contrato (`/Shared`) | Implementado por | Usado por |
|---|---|---|
| `INotificationPublisher.Publish(NotificationRequest)` (síncrono, só adiciona ao `DbContext` sem salvar; ignora destinatário = ator; dedupe só em memória; sem `DedupeKey`), `NotificationTypes`, `NotificationDataKeys` | Notifications | Reservations (`RequestReservationUseCase`, `ReviewReservationUseCase`), Matches (`UpdateMatchUseCase`, `UpdateSeriesUseCase`, `CancelMatchUseCase`, `CancelOccurrenceUseCase`, `CancelSeriesUseCase`, via `MatchNotifications`) |
| `IOccurrenceRecipientsLookup` (`GetRecipientsAsync(occurrenceIds, statuses)` → `OccurrenceRecipient(OccurrenceId, UserId, ActiveReservationStatus)`; uma consulta em lote, sem tracking; não exclui o organizador) | Reservations | Matches (destinatários de R5/R6, sob o lock), Notifications (`SendMatchRemindersJob`) |
| `IUserEmailLookup` (`GetDeliverableEmailsAsync(userIds)` → `IReadOnlyDictionary<Guid, string?>`; `null` se sem e-mail confirmado; em lote, sem tracking) | Identity (`UserEmailLookup`) | Notifications (`SendNotificationEmailsJob`); **Notifications depende de Identity só por este contrato** (ADR 0003) |
| `IOccurrenceScheduleLookup` (`GetStartingBetweenAsync(fromUtc, toUtc)` → `OccurrenceScheduleItem(OccurrenceId, MatchId, StartsAt)`; ocorrências `Active` de partidas `Active`) | Matches | Notifications (`SendMatchRemindersJob`) |

**Publicação transacional:** a notificação entra **na mesma transação do evento de negócio**, depois de todas as checagens e nunca em idempotência/rollback/`dryRun`. `RequestReservation`: `Publish` antes do `SaveChangesAsync` existente (o `catch` do índice único de reservas filtra pelo nome do índice e o `ChangeTracker.Clear()` descarta a notificação); `ReviewReservation`: `Publish` após `affected == 1`, com um `SaveChangesAsync` imediatamente antes do `CommitAsync` (a transição usa `ExecuteUpdateAsync`); editar/cancelar partida, ocorrência e série: destinatários lidos **sob o lock em lote** (ADR 0017) e gravados no `SaveChanges` do caso de uso. Falha do `INSERT` reverte a operação (P-5). O item 4 do ADR 0008 (trabalho assíncrono depois do commit) vale para e-mail/efeitos externos, não para esta linha. **Texto e link são renderizados na leitura** (payload só com ids; ADR 0019, P-1).

**Tipos sem e-mail (spec 0026, ADR 0030):** `MatchChatMessages` é só feed e push; o publisher mantém um conjunto de tipos sem e-mail e grava a linha já com `EmailStatus = Skipped` (sem depender do job). Todo tipo novo exige: constante em `NotificationTypes`, `IsKnownType` e `BuildLink` no resolver, texto no `NotificationRenderer`, push no `NotificationPushRenderer` (só nome e data da partida) e, se tiver e-mail, template no `NotificationEmailRenderer`.

**Fluxo do e-mail (spec 0019, ADR 0020):** o publisher e o lembrete gravam `EmailStatus = Pending` na própria linha; `SendNotificationEmailsJob` (recorrente `notification-emails`, a cada minuto, só com `Hangfire:StartServer` ligado) falha órfãos (`Sending` há mais de 15 min), ignora expirados (24 h) e reivindica um lote por `FOR UPDATE SKIP LOCKED` em autocommit; resolve o destinatário por `IUserEmailLookup`, renderiza com `NotificationEmailRenderer` (compartilha `NotificationContentResolver` com o feed) e envia por `INotificationEmailSender` (Resend; fake em `Development`). Falha transitória volta a `Pending` com espera de 1 e 5 min entre as 3 tentativas; 4xx permanente vira `Failed`; falha de e-mail nunca afeta a ação original. Links com `FRONTEND_URL`.

**Fluxo do lembrete:** `SendMatchRemindersJob` é recorrente (`IRecurringJobManager`, id `match-reminders`, a cada 10 min, registrado em `Program.cs` só com `Hangfire:StartServer` ligado): lê as ocorrências na janela via `IOccurrenceScheduleLookup`, os `Confirmed` via `IOccurrenceRecipientsLookup` e grava por SQL cru em autocommit com `ON CONFLICT DO NOTHING` no índice único parcial (idempotente, sem lock). **Extensível:** a linha de `Notification` é a fonte única dos eventos; o e-mail (0019) reaproveita os gatilhos e envia depois do commit por job com `notificationId`.

**Raiz das fatias para a skill `refactor-slices`:** `src/Modules` — ainda não aplicável, porque a skill não foi instalada nesta fase (projeto do zero, sem código para auditar). Ver `AGENTS.md` para como ativá-la depois.

## Arquitetura-alvo (camadas dentro de cada módulo)

Dentro de cada módulo, por camada, de dentro para fora:

1. **Domain** — entidades, value objects, regras de negócio puras. Não depende de nenhuma outra camada.
2. **Application** — casos de uso, orquestração, interfaces que a Infrastructure implementa. Depende só de Domain.
3. **Infrastructure** — EF Core, repositórios, integrações externas (Google Maps, Resend, Supabase Storage, Hangfire). Depende de Application e Domain; implementa as interfaces que Application define.
4. **Presentation/API** — controllers, DTOs de entrada/saída, validação de request. Depende só de Application (nunca de Infrastructure diretamente; a injeção de dependência resolve a implementação).

## Dados e multi-tenancy

**Single-tenant** (decidido, ADR 0004): não há coluna ou chave de isolamento por organização em nenhuma entidade. Uma única base de usuários e partidas.

Entidades principais (detalhamento completo em `DATA.md`): `User`, `UserProfile`, `UserPreference`, `SportCategory`, `CompetitionLevel`, `Match`, `MatchOccurrence`, `MatchLocation`, `MatchReservation` (a lista de espera é o status `Waitlisted`, sem entidade própria, ADR 0018), `Notification`, `UserReport`.

## Integrações

Detalhamento completo em `INTEGRATIONS.md`. Resumo:

- **Google Maps Platform** — **só no back-end**: geocodificação, busca de endereço, imagens de local (Google Places), respeitando termos de atribuição.
- **MapLibre GL JS + supercluster + tiles OpenStreetMap** — mapa exibido no navegador, sem chave (ADR 0021; implementado, spec `0016-interactive-map`).
- **Resend** — envio de e-mail transacional.
- **Supabase Storage** — upload de imagens de partida (S3-compatível).

## Decisões já tomadas

| Decisão | ADR |
|---|---|
| Banco de dados: PostgreSQL + PostGIS | `.adrs/0001-banco-postgres-postgis.md` |
| Autenticação: ASP.NET Core Identity, só e-mail/senha | `.adrs/0002-autenticacao-identity.md` |
| Estilo arquitetural: Monólito Modular por módulo, regra de dependência por contratos públicos | `.adrs/0003-monolito-modular-por-modulo.md` |
| Single-tenant | `.adrs/0004-single-tenant.md` |
| Hospedagem 100% free tier (Vercel + Render + Supabase) | `.adrs/0005-hospedagem-free-tier.md` |
| Padrão de testes (pirâmide pragmática, Playwright, sem TDD obrigatório) | `.adrs/0006-padrao-de-testes.md` |
| Esquema de sessão: JWT de acesso + refresh rotativo, mesma origem front/back via rewrite do Next.js | `.adrs/0009-esquema-de-sessao-jwt.md` |
| Capacidade (`TotalCapacity`/`MinimumPlayers`) mora em `MatchOccurrence`, não em `Match` | `.adrs/0010-capacidade-na-ocorrencia.md` |
| Mapa no navegador: MapLibre GL JS + supercluster, tiles OpenStreetMap sem chave | `.adrs/0021-mapa-no-navegador-maplibre-supercluster.md` |
| Link curto por partida: página pública `/p/<código>` (front) e rota anônima `GET /api/v1/matches/share/{code}` (back), com código de 8 caracteres por partida; exceção à regra 1 de `BUSINESS.md` decidida pelo responsável em 2026-12-14 (ADR em status `proposto` até o aceite de Bruno) | `.adrs/0038-link-curto-e-pagina-publica-da-partida.md` |

## Dívidas e lacunas conhecidas

- Versão do Postgres gerenciada pelo Supabase em produção ainda A DEFINIR (confirmar no provisionamento real, fora do escopo de código).
- NetArchTest ainda não implementado — gate 7 de `QA.md` continua "A DEFINIR" até existir.
- `refactor-slices` não foi instalada nesta fase (sem código suficiente para auditar); a arquitetura-alvo acima é a referência para quando ela for ativada.
- **`MatchLocation.Coordinates` (Domain, módulo Matches) depende de `NetTopologySuite.Geometries.Point`** (spec 0006), divergindo de "Domain não depende de nada" — mesmo molde de dívida já aceito para EF Core em Application (ADR 0008). Alternativa considerada e descartada: um value object próprio (`Coordinate { double Latitude, double Longitude}`) convertido para `Point` só em Infrastructure via `ValueConverter` — descartada porque quebraria a tradução de funções espaciais em LINQ (`Distance`, `IsWithinDistance`) que a spec de descoberta (0008, implementada) usa diretamente sobre a própria propriedade, em `ListMatchesUseCase`. Pacote fixado em `2.6.0` (mesma versão já resolvida transitivamente pelo host via `Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite`).

## Regras ao evoluir a arquitetura

- Nova categoria esportiva ou nível de competição: adicionar ao enum/tabela existente, nunca criar módulo novo só para isso.
- Mudança de schema de dados que afete reservas, capacidade ou waitlist: regra de negócio crítica — qualquer mudança exige ADR e teste automatizado específico (ver `QA.md`).
- Nenhum módulo pode importar o tipo de entidade (ou `IEntityTypeConfiguration<T>`) de outro módulo — violação é bloqueante (gate automático, quando implementado). O `DbContext` em si é compartilhado por design (ADR 0008); a barreira é por entidade, não pela instância do `DbContext`.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Stack geral | decidido | PRD + confirmação explícita (decisão cara de reverter) | Base de todo o desenvolvimento | — |
| Monólito modular por módulo, regra de contratos públicos | decidido | Rodada de arquitetura, 2026-12-04 | Define estrutura de pastas e gate de CI futuro | — |
| Single-tenant | decidido | Esclarecido após resposta ambígua, 2026-12-04 | Modelo de dados sem isolamento por organização | — |
| Gate automático de dependência (NetArchTest) | decidido (sugestão aprovada) | Rodada de arquitetura, 2026-12-04 | Vira gate-alvo em QA.md e uma das primeiras specs | — |
| Versões de dependências | decidido | Confirmadas nos manifestos reais (`package.json`, `.csproj`, `global.json`) — Fatias 1–4 | Registradas na tabela "Stack" acima | — |
| Localização da camada Presentation/API | decidido | Fatia 2, ADR 0007 | Presentation dentro de cada módulo; `src/Api` como host fino | — |
| Descoberta/filtros/geolocalização ficam em Matches, não num módulo `Discovery` separado | decidido e implementado | Advisor, spec `0008-location-discovery-filters`, 2026-12-07 | Corrige a árvore de pastas-alvo (acima), antes inconsistente com o resto deste documento; evita leitura cross-module de `Match`/`MatchLocation` por um módulo novo (ADR 0003/0008) | — |
| Detalhes da partida: `/matches/*` fora do `proxy.ts` (preview OG público via `GET /api/v1/matches/{id}/preview`), destino pós-auth em `localStorage` com validade de 24 h, nome do organizador via contrato `IUserDisplayNameLookup` em `/Shared` | aceito (ADR 0012) | Spec `0009-match-details`, 2026-12-07 | Exceção pública limitada ao preview; conteúdo protegido por `AuthProvider` + API autenticada; Matches não importa `UserProfile` | Bruno (confirmação no PR) |
| Trava de capacidade por contador `ConfirmedCount` + `CHECK` + `UPDATE` condicional sob lock de linha; módulo Reservations com contratos `IOccurrenceSeatGate`, `IOccurrenceInfoProvider`, `IUserBirthDateLookup`, `IReservationStatusLookup`, `IOrganizerReservationInitializer` em `/Shared` | aceito (ADR 0013) | Spec `0010-reservation-request-auto-approval-capacity`, 2026-12-07 | Regra mais crítica do produto garantida pelo banco; a 0011 reaproveita o mesmo mecanismo | Bruno (confirmação no PR) |
| Ciclo de vida da reserva: transições condicionais sob o lock da ocorrência, `ReleaseAsync` booleano, invariante "toda escrita em reserva/contador exige o lock", contratos `GetMyReservationAsync` e `GetDisplayNamesAsync` | aceito (ADR 0014) | Spec `0011-reservation-manual-review-cancellation`, 2026-12-07 | Completa o ciclo da reserva sem trava nova nem migration; premissas P-A/P-B/P-E vetáveis | Bruno (confirmação no PR) |
| Recorrência: série = `Match` com N `MatchOccurrence` (geração atômica na criação, sem migration, padrão não persistido), detalhes/preview por `occurrenceId`, guarda `series-not-supported` em editar/cancelar série (**renomeada para `series-scope-required` pela 0014**), reservas do organizador ocultas em `/me/reservations` | aceito | Spec `0013-match-recurrence-creation`, ADR 0016 (aceito), 2026-12-10 | Edição/cancelamento de série entregues na 0014; rever a guarda se alguma spec adicionar ocorrências a um `Match` existente | Bruno (aceite do ADR) |
| Leitura agregada entre módulos para "Minhas Partidas": contratos `IOccurrenceSummaryLookup` e `IOccurrencePendingCountLookup` em `/Shared`, paginação em memória de `/me/reservations` com teto de 1.000, sem migration | aceito | Spec `0012-my-matches`, ADR 0015 (aceito), 2026-12-10 | Mantém as fronteiras de módulo; evolução: `IX_MatchReservations_UserId` e paginar em SQL | Bruno (aceite do ADR) |
| Edição/cancelamento por ocorrência e por série: lock em lote interno de Matches (ordem total por `Id`, `FOR NO KEY UPDATE`, travando todas as ocorrências em toda operação que pode escrever no `Match`), `GetOccurrencesWithConfirmedOtherThanAsync` em `/Shared`, sem override por ocorrência e sem migration | aceito (ADR 0017) | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 (B1 opção A decidida pelo responsável) | Estende o invariante do ADR 0014 item 2; desvio do texto literal de R3 registrado no ADR; override por ocorrência é spec futura | Bruno (aceite do ADR) |
| Notificações in-app: contrato `INotificationPublisher` síncrono na mesma transação do evento, contratos `IOccurrenceRecipientsLookup`/`IOccurrenceScheduleLookup`, texto/link renderizados na leitura, lembrete por job recorrente idempotente no banco, migration aditiva `AddNotifications` | aceito (ADR 0019) | Spec `0018-in-app-notifications`, 2026-12-11 (premissas P-1 a P-10 vetáveis no ADR) | Atomicidade evento + notificação; sem mediator; o lembrete depende do servidor Hangfire acordado (hibernação do Render free, ADR 0005) | Bruno (aceite do ADR) |
