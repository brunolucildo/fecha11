# Dados — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (modelo lógico); o schema real, quando existir, é a fonte de verdade técnica.
> **Status:** parcialmente implementado — `User`/`RefreshToken` (specs 0002/0003), `UserProfile`/`UserPreference` (spec 0005) e `SportCategory`/`CompetitionLevel`/`Match`/`MatchOccurrence`/`MatchLocation` (spec 0006) e `MatchReservation` + `MatchOccurrence.ConfirmedCount` (spec 0010) já existem de verdade; o restante do modelo abaixo continua sendo o alvo.
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção "Schema real implementado" adicionada em 2026-12-06 após a spec 0005; seção de partidas atualizada em 2026-12-06 após a implementação da spec 0006)

## Entidades e relacionamentos

```
User (Identity) 1─1 UserProfile
User            1─1 UserPreference
User            1─N Match                 (organizador)
User            1─N MatchReservation      (participante)
User            1─N Notification
User            1─N UserReport            (autor da denúncia)
User            1─N RefreshToken

Match           N─1 SportCategory
Match           N─1 CompetitionLevel
Match           1─1 MatchLocation
Match           1─N MatchOccurrence

MatchOccurrence 1─N MatchReservation   (a lista de espera é o status `Waitlisted` de MatchReservation; não há entidade própria, ADR 0018)
```

Descrição resumida de cada entidade (PRD §5, lista avaliada e aprovada):

| Entidade | Papel |
|---|---|
| `User` | Identidade do usuário (ASP.NET Core Identity): e-mail, hash de senha, status de verificação. |
| `UserProfile` | Nome completo, foto, data de nascimento, telefone, endereço, cidade/estado/CEP. |
| `UserPreference` | Categorias e níveis preferidos, faixa etária preferida, distância máxima, dias/horários disponíveis. |
| `SportCategory` | Futsal, Society, Campo (extensível). |
| `CompetitionLevel` | Recreativo, Rachão, Campeonato. |
| `Match` | Série de partida: nome, descrição, categoria, nível, faixa etária, preço, instruções do organizador, modo de aprovação. **Série = `Match` com N `MatchOccurrence`** (spec 0013): o padrão de recorrência **não é persistido** (sem coluna; ADR 0016), só o conjunto de ocorrências geradas na criação, que não muda depois (a 0014 não precisou de coluna: editar/cancelar opera sobre as ocorrências existentes, sem migration). Capacidade mora em `MatchOccurrence`, não aqui (ADR 0010). **Capa (spec 0015, ADR 0023):** `CoverImageSource` (`None`/`Upload`/`GooglePlace`), `CoverImageKey` (objeto no bucket, só `Upload`) e `CoverPlaceId` (só `GooglePlace`); nenhuma foto do Google é persistida. |
| `MatchOccurrence` | Uma data/horário específico: capacidade (`TotalCapacity`/`MinimumPlayers`) e vagas próprias, participantes, status próprio (ADR 0010). Desde a spec 0010 também guarda `ConfirmedCount` (reservas `Confirmed`), com `CHECK`; vagas disponíveis = `TotalCapacity - ConfirmedCount` (ADR 0013). |
| `MatchLocation` | Endereço, coordenadas (`geography(point,4326)`, geocodificadas via Google Maps — spec 0006), bairro/cidade (visível antes da aprovação) vs. endereço completo (só após aprovação). A coordenada armazenada **nunca** sai em resposta; a listagem expõe só uma versão aproximada (2 casas decimais, ≈ 1,1 km) para o pin do mapa (spec 0016, ADR 0022), calculada em memória, sem coluna nova. |
| `MatchReservation` | Reserva de um usuário numa ocorrência: estado (pendente/confirmada/rejeitada/cancelada/removida/em espera). A fila de espera de uma ocorrência lotada **é** o conjunto de reservas `Waitlisted` (spec 0017, ADR 0018; não existe tabela `MatchWaitlist`). **Implementada (spec 0010)**, módulo Reservations; ver "Reservas e capacidade (spec 0010)" abaixo. |
| `Notification` | Notificação in-app: tipo de evento (string extensível), payload só com ids, lida/não lida. **Implementada (spec 0018)**, módulo Notifications; ver "Notificações (spec 0018, ADR 0019)" abaixo. O canal e-mail (spec 0019, ADR 0020) usa esta mesma linha como outbox: colunas `Email*` (ver abaixo). |
| `UserReport` | Denúncia de usuário ou partida, para moderação. |
| `RefreshToken` | Sessão de refresh (spec 0003, implementada): `Id`, `UserId`, `FamilyId` (agrupa a cadeia de rotação nascida do mesmo login), `TokenHash` (SHA-256 do token opaco, nunca o valor em texto puro), `CreatedAt`, `ExpiresAt` (absoluto por família, 30 dias desde o login, não estende a cada rotação), `RevokedAt`, `ReplacedByTokenHash` (só auditoria). Índice único em `TokenHash`, índice em `FamilyId`. |

**Não criadas (sem necessidade confirmada ainda):** `MatchParticipant` como entidade separada — o PRD listava como "se necessário"; por ora, participante confirmado é simplesmente uma `MatchReservation` com estado `Confirmada`, sem entidade própria. Criar só se surgir uma necessidade concreta que `MatchReservation` não resolva.

## Schema real implementado (spec 0005, módulo Users)

`UserProfile` e `UserPreference` já existem de verdade (migrations `AddProfilePersonalFields`, `AddUserPreferences`). `SportCategory`/`CompetitionLevel`/`TimeOfDay` usados por `UserPreference` são **enums locais ao módulo Users** nesta fase — não a entidade compartilhada `SportCategory`/`CompetitionLevel` da tabela acima, que só nasce com a spec 0006 (módulo Matches); reconciliação entre os dois fica para quando 0006/0008 precisarem dela (dívida registrada, não destrutiva).

**`UserProfile`** (tabela existente desde a spec 0002, expandida):

| Coluna | Tipo (Postgres) | Observação |
|---|---|---|
| `Id` | `uuid` | mesmo `Guid` do `AspNetUsers` (FK 1–1, `CrossModuleRelationships.cs`, única exceção de cascata cross-módulo, ADR 0008) |
| `FullName` | `text` | não editável via API (fica como veio do cadastro) |
| `PhotoUrl` | `text`, `NULL` | somente leitura nesta fase — sempre `null` (sem upload real ainda) |
| `BirthDate` | `date`, `NULL` | validado contra `America/Sao_Paulo` (não no futuro) e não anterior a 1900 |
| `Phone` | `character varying(20)`, `NULL` | só dígitos (10–11), DDD + número |
| `AddressStreet` | `character varying(200)`, `NULL` | |
| `AddressCity` | `character varying(100)`, `NULL` | |
| `AddressState` | `character varying(2)`, `NULL` | UF, validada contra a lista fechada das 27 |
| `AddressZipCode` | `character varying(8)`, `NULL` | só dígitos |

**`UserPreference`** (tabela nova, 1–1 por `Id` compartilhado com `UserProfile` — a FK aponta para `UserProfiles.Id`, não diretamente para `AspNetUsers.Id`, para não reabrir a exceção de cascata do ADR 0008; ver `UserPreferenceConfiguration`):

| Coluna | Tipo (Postgres) | Observação |
|---|---|---|
| `Id` | `uuid` | mesmo `Guid` de `UserProfile`/`AspNetUsers`, `ValueGeneratedNever` |
| `PreferredSportCategories` | `text[]`, `NOT NULL DEFAULT '{}'` | nomes do enum local `SportCategory` (`Futsal`, `Society`, `Campo`), nunca `integer[]` — evita acoplar ao valor numérico/ordem do enum |
| `PreferredCompetitionLevels` | `text[]`, `NOT NULL DEFAULT '{}'` | nomes do enum local `CompetitionLevel` |
| `MinPreferredAge` | `integer`, `NULL` | 0–120 se presente |
| `MaxPreferredAge` | `integer`, `NULL` | 0–120 se presente, `>= MinPreferredAge` |
| `MaxDistanceKm` | `integer`, `NULL` | 1–500 se presente |
| `AvailableWeekdays` | `text[]`, `NOT NULL DEFAULT '{}'` | nomes de `System.DayOfWeek` em inglês (ex. `Sunday`) |
| `PreferredTimesOfDay` | `text[]`, `NOT NULL DEFAULT '{}'` | nomes do enum local `TimeOfDay` (`Manha`, `Tarde`, `Noite`) |

Todas as colunas de lista são mapeadas como *primitive collection* do EF Core 10 com `.ElementType().HasConversion<string>()` — grava o **nome** do enum como texto, nunca o inteiro. Não existe linha de `UserPreference` garantida para todo usuário (ao contrário de `UserProfile`, criada no registro): a ausência de linha significa "sem preferência salva ainda"; `GET`/`PUT /api/v1/me/preferences` fazem upsert (ver `API.md`).

## Fonte de verdade

O banco de produção (PostgreSQL, via Supabase) é a fonte de verdade dos dados. O modelo lógico acima é o alvo; o schema real (migrations do EF Core) é o que vale quando o projeto existir.

## Migrations

- EF Core Migrations, aplicadas pelo próprio pipeline de deploy (ambiente de produção) ou localmente (ambiente local).
- ⚠ A DEFINIR: processo exato de aplicar migration em produção (automático no deploy vs. passo manual) — impacto: afeta o pipeline de CI/CD descrito em `INFRASTRUCTURE.md` — dono: Bruno, a decidir na spec de fundação do projeto.

## Políticas de acesso

- Nenhuma entidade tem coluna de isolamento por organização (single-tenant, ver `ARCHITECTURE.md`).
- `UserProfile` (endereço, data de nascimento completa, telefone) nunca é exposto publicamente por padrão — só ao próprio usuário (ver `SECURITY.md`).
- `MatchLocation` expõe só bairro/cidade/distância antes da aprovação; endereço completo só ao participante confirmado.

## Retenção

- Ao usuário solicitar exclusão de conta: dados pessoais (`UserProfile`) são **anonimizados** (nome, e-mail, telefone, endereço substituídos por um placeholder), mas o histórico de `Match`/`MatchReservation` permanece, para não quebrar o histórico de outros participantes (decidido, ver `BUSINESS.md` e `SECURITY.md`).
- ⚠ A DEFINIR: prazo de retenção de notificações antigas (tabela `Notifications` existe desde a spec 0018, sem expurgo) e de reservas canceladas/rejeitadas (ex.: expurgo após N meses) — impacto: baixo, não bloqueante — dono: Bruno, a decidir quando a feature de exclusão de conta for especificada (P1/P2).
- **Dívida aceita (spec 0003, ADR 0009):** linhas de `RefreshToken` expiradas/revogadas não são apagadas automaticamente ainda — fora de escopo, revisitar junto com o item acima.

## Volumes

Escala inicial esperada: **pequena** (premissa documentada, decidida pelo responsável) — sem necessidade de índices ou particionamento além do básico no MVP. Revisitar se o tráfego real crescer.

## Índices críticos

- **`MatchLocation.Coordinates`** (não "localização herdada de `Match`" — `MatchLocation` é a entidade própria, 1–1 com `Match`, que guarda `geography(point,4326)`, spec 0006): índice **GiST**, **implementado** (migration `20261207142523_AddMatchLocationCoordinatesGistIndex`, spec 0008, fatia 1b — `MatchLocationConfiguration.Configure`, `.HasAnnotation("Npgsql:IndexMethod", "gist")`) para a busca por proximidade (`IsWithinDistance` → `ST_DWithin`, usado por `ListMatchesUseCase`, nunca `.Distance(...) <= raio`, que não usa o índice).
- **`MatchOccurrence.StartsAt`**: índice B-tree comum, **implementado** (migration `20261207134631_AddMatchOccurrenceStartsAtIndex`, spec 0008, fatia 1a — `MatchOccurrenceConfiguration.Configure`), para o filtro base `StartsAt > now`, a ordenação `Soon`/"em breve" e o filtro `startsOnDate` (spec 0008).
- `MatchReservation`: índice **único parcial** `UX_MatchReservations_UserId_OccurrenceId_Active` em `(UserId, OccurrenceId) WHERE "Status" IN ('Pending', 'Confirmed')`, **implementado** (migration `AddMatchReservations`, spec 0010) — é a trava que, junto com a transação de capacidade, garante a regra "usuário não reserva a mesma ocorrência duas vezes" e, por ser parcial, permite nova reserva depois de `Cancelled`/`Rejected`/`Removed`. Índice comum `(OccurrenceId, Status)`.

## Reservas e capacidade (spec 0010, ADR 0013; ciclo de vida, spec 0011, ADR 0014)

**`MatchOccurrence.ConfirmedCount`** (`integer NOT NULL DEFAULT 0`, dono: módulo Matches): número de reservas `Confirmed` da ocorrência. `CHECK "CK_MatchOccurrences_ConfirmedCount" (0 <= ConfirmedCount AND ConfirmedCount <= TotalCapacity)`. Só o contrato `IOccurrenceSeatGate` altera o valor depois da criação; na criação da partida ele nasce `1` (o organizador). A propriedade é mapeada para ser gravada só no `INSERT` (nenhuma entidade rastreada a sobrescreve num `UPDATE`). Capacidade 1 nasce lotada (o organizador ocupa a vaga). O contador deve sempre ser igual ao número de reservas `Confirmed` da ocorrência (teste dedicado).

**`MatchReservation`** (módulo Reservations, tabela `MatchReservations`):

| Coluna | Tipo (Postgres) | Observação |
|---|---|---|
| `Id` | `uuid` | gerado pela aplicação |
| `OccurrenceId` | `uuid` | FK para `MatchOccurrences`, `Cascade` (a ocorrência nunca é apagada fisicamente; cancelar só muda status); declarada só no host (`CrossModuleRelationships`) |
| `UserId` | `uuid` | FK para `AspNetUsers`, `Restrict`; declarada só no host |
| `Status` | `varchar(20)` | texto: `Pending`, `Confirmed`, `Rejected`, `Cancelled`, `Removed`, `Waitlisted`; a spec 0010 produz `Pending` e `Confirmed`; a spec 0011 produz `Rejected`, `Cancelled` e `Removed`; a spec 0017 produz `Waitlisted` (entrar na espera, ADR 0018) |
| `PaymentStatus` | `varchar(10)` | texto: `Pending` (padrão) ou `Paid` (spec 0028, ADR 0032): controle **manual** do pagamento combinado fora do app; não muda ao cancelar/remover a reserva (registro histórico) |
| `PaymentUpdatedAt` | `timestamptz` | nulo | última marcação/reversão pelo organizador; `UpdatedAt` **não** muda nessa operação |
| `CreatedAt`, `UpdatedAt` | `timestamptz` | |

- **Pagamento manual (spec 0028, ADR 0032):** só o registro do que o organizador informou; o Fecha11 nunca processa nem retém dinheiro. Vale para reserva `Confirmed` que não é a do organizador, em partida paga. Migration aditiva `AddReservationPaymentStatus` (default `'Pending'` preenche as linhas existentes; o `Down` remove as colunas e perde o registro).
- **Assinatura do organizador (spec 0029, ADR 0033):** `OrganizerSubscriptions` (`Id`, `UserId` FK `Restrict` para `AspNetUsers` declarada no host, **único**; `Status` texto `Active|PastDue|Ended`; `GatewayCustomerId`/`GatewaySubscriptionId` (≤ 200, o segundo **único**); `CurrentPeriodEnd`; `CancelAtPeriodEnd`; `CreatedAt`/`UpdatedAt`) espelha o gateway — nenhum dado de cartão. `BillingWebhookEvents` (`EventId` PK ≤ 200, `ReceivedAt`) torna o webhook idempotente e é gravado na mesma transação do estado. Os ids do gateway nunca saem na API. Obrigação da futura exclusão/anonimização de conta: cancelar a assinatura no gateway antes.
- **Pendente não consome vaga:** só `Confirmed` entra em `ConfirmedCount`.
- **Transições de status (spec 0011, ADR 0014):** `Pending → Confirmed` (aprovar, consome vaga), `Pending → Rejected` (rejeitar), `Pending | Confirmed → Cancelled` (o dono cancela), `Confirmed → Removed` (o organizador remove outro usuário). `Rejected`, `Cancelled` e `Removed` são finais; quem quiser voltar faz um novo pedido (o índice único parcial só barra `Pending`/`Confirmed`). Sair de `Confirmed` (cancelar ou remover) decrementa `ConfirmedCount` na mesma transação; rejeitar não toca o contador. Cada transição é um `UPDATE` condicional (`WHERE Id = ? AND Status = esperado`) que atualiza `UpdatedAt` e exige 1 linha afetada, sob o lock da ocorrência. Invariante: toda escrita em `MatchReservations` e em `ConfirmedCount` exige o lock da ocorrência.
- **Lista de espera (spec 0017, ADR 0018):** `Waitlisted` **não consome vaga** e não entra em `ConfirmedCount`. Novas transições: criada direto em `Waitlisted` (entrar, só com a ocorrência lotada), `Waitlisted → Confirmed` (o organizador convida; consome vaga com a mesma trava da aprovação) e `Waitlisted → Cancelled` (o dono sai; não toca o contador). A ordem da fila é `CreatedAt` (lido depois do lock da ocorrência) e depois `Id`. **Índice:** o índice único parcial `UX_MatchReservations_UserId_OccurrenceId_Active` continua cobrindo só `Pending`/`Confirmed` (sem migration); a unicidade da espera por usuário e ocorrência vem da checagem sob o lock (toda escrita em reserva passa por ele). Evolução registrada no ADR 0018: incluir `Waitlisted` no filtro do índice por migration, como defesa em profundidade, quando surgir escritor fora do lock.
- **Sem migration na spec 0011:** nenhuma tabela, coluna ou índice novo; `Status` e `UpdatedAt` já existiam.
- **`UpdatedAt`** muda em toda transição de status; é ele que ordena o histórico do usuário na ocorrência para decidir o último desfecho exibido em `myLastOutcome` (`Rejected`/`Removed`; `Cancelled` não gera aviso). `CreatedAt` continua sendo o horário do pedido e ordena a lista do organizador.
- **Organizador:** é uma reserva `Confirmed` da própria ocorrência desde a criação da partida (mesma `SaveChanges`), consumindo 1 vaga. A migration `AddMatchReservations` faz o backfill (idempotente, SQL em `MatchReservationBackfill.Sql`) para as ocorrências já existentes e recalcula `ConfirmedCount` pela contagem real.
- **Cancelar ocorrência ou série (spec 0014, ADR 0017):** `MatchOccurrence.Status = Cancelled` com o `Match` ainda `Active` é um estado **normal e produzido** pela 0014 (cancelar uma data, ou a série com datas já realizadas). `Match.Status` só vira `Cancelled` quando, depois da operação, **todas** as ocorrências estão `Cancelled` (partida única: as duas juntas, como antes; série com data realizada ativa: o `Match` segue `Active`). Cancelar **não altera reservas nem `ConfirmedCount`**: reservas `Pending`/`Confirmed` de data cancelada permanecem como estão e a leitura as classifica como `MatchCancelled`. Datas passadas nunca são alteradas pela edição ou cancelamento da série. Sem coluna nova nem migration; o lock em lote das ocorrências de uma partida é descrito em `ARCHITECTURE.md`.
- **Cancelar a partida** não altera reservas nem o contador (a 0012 depende disso). Reservas `Pending` de partida cancelada ou já realizada permanecem `Pending` (premissa P-B da 0011, vetável) e as ações de aprovar, rejeitar, cancelar e remover passam a responder `409 occurrence-closed`; a 0012 precisa tratar esse estado.
- **Leituras da spec 0012 (sem mudança de esquema, ADR 0015):** `GET /me/reservations` consulta `MatchReservations` por `UserId` (e `Status <> 'Waitlisted'`), ordenada por `CreatedAt` e `Id` com teto de 1.000 linhas; `GET /me/matches` junta ocorrência e partida por `Match.OrganizerId` (índice existente) e conta `Pending` por ocorrência. **Não há índice por `UserId` em `MatchReservations`** (o índice único parcial `(UserId, OccurrenceId)` só cobre `Pending`/`Confirmed`): a consulta é scan sequencial, aceito na escala do MVP. Evolução, quando houver tráfego real: `IX_MatchReservations_UserId` (migration) e paginar em SQL.
- **Retenção:** reservas não têm expurgo definido (prazo de retenção segue A DEFINIR, abaixo). Exclusão de conta mantém o histórico (anonimização, ver acima); a FK `Restrict` em `UserId` impede apagar usuário com reserva.
- **`Down` da migration é destrutivo depois de haver uso real:** apaga a tabela inteira (todas as reservas reais). Só com confirmação explícita do responsável.

## Notificações (spec 0018, ADR 0019)

Tabela `Notifications` (migration aditiva `AddNotifications`, sem backfill), módulo Notifications:

| Coluna | Tipo (Postgres) | Observação |
|---|---|---|
| `Id` | `uuid` | PK, gerado pela aplicação |
| `UserId` | `uuid` | destinatário; FK para `AspNetUsers`, `Restrict`, declarada só em `CrossModuleRelationships.cs` (ADR 0008) |
| `Type` | `character varying(64)` | string livre e extensível (um valor de `NotificationTypes`); sem enum, sem constraint |
| `PayloadJson` | `jsonb` | **só ids e dados não pessoais**: `matchId`, `occurrenceId`, `actorUserId`, `occurrenceCount` (série). Sem `matchName`, sem nome de pessoa, sem texto: texto e link são renderizados na leitura (ADR 0019, P-1) |
| `DedupeKey` | `character varying(128)`, `NULL` | idempotência do job de lembrete (`occurrenceId`); nulo nos gatilhos de negócio |
| `ReadAt` | `timestamptz`, `NULL` | nulo = não lida |
| `CreatedAt` | `timestamptz` | |

Índices: `IX_Notifications_UserId_CreatedAt_Id` (`UserId`, `CreatedAt DESC`, `Id DESC`: o feed), `IX_Notifications_UserId_Unread` (parcial em `UserId` `WHERE "ReadAt" IS NULL`: contagem de não lidas) e `UX_Notifications_UserId_Type_DedupeKey` (único parcial em `UserId`, `Type`, `DedupeKey` `WHERE "DedupeKey" IS NOT NULL`: um lembrete por usuário e ocorrência).

**Privacidade e retenção:** nenhum nome de terceiro é gravado; ao anonimizar um usuário, o nome nas notificações de quem o viu como ator some na leitura (fallback "Participante"), sem tocar na tabela. **Na futura exclusão de conta, as notificações do próprio titular (`UserId` = titular) podem ser apagadas** (a spec de exclusão decide). Retenção/expurgo de notificações antigas continua **A DEFINIR** (não bloqueante, dono Bruno): a tabela cresce sem limite até lá (dívida).

### Outbox de e-mail em `Notifications` (spec 0019, ADR 0020)

Migration aditiva `AddNotificationEmailOutbox`, **sem backfill**:

| Coluna | Tipo (Postgres) | Observação |
|---|---|---|
| `EmailStatus` | `smallint NOT NULL DEFAULT 0` | `0 None` (legado: nunca enviado), `1 Pending`, `2 Sending`, `3 Sent`, `4 Skipped`, `5 Failed` (enum `NotificationEmailStatus`). Linhas anteriores à migration ficam em `0` (nenhum e-mail retroativo); só código novo grava `1` |
| `EmailAttempts` | `smallint NOT NULL DEFAULT 0` | tentativas já reivindicadas (máx. 3) |
| `EmailClaimedAt` | `timestamptz NULL` | quando o job reivindicou o item (base da detecção de órfão: `Sending` há mais de 15 min vira `Failed`) |
| `EmailNextAttemptAt` | `timestamptz NULL` | não reenviar antes deste instante (espera de 1 e 5 min entre as 3 tentativas) |
| `EmailSentAt` | `timestamptz NULL` | quando o Resend aceitou |

Índice parcial `IX_Notifications_EmailOutbox` em `CreatedAt` `WHERE "EmailStatus" IN (1, 2)` (a varredura do job). **O endereço de e-mail do destinatário nunca é gravado** nesta tabela: é lido do Identity no envio. **Critério de "entregável":** `Email != null && EmailConfirmed`; a futura anonimização de usuário deve deixar o placeholder não entregável (senão o job tentaria enviar ao placeholder). **Privacidade:** o e-mail enviado carrega ao Resend o nome de exibição de terceiros e o nome da partida (`SECURITY.md`). **Retenção:** as colunas `Email*` acompanham a retenção da `Notification` (A DEFINIR, sem expurgo). **Dívida:** sem opt-out/preferência por tipo ou canal (LGPD/UX).

## Fuso horário e janelas de horário (canônico, spec 0008)

Todo filtro de data/hora de `ListMatchesUseCase` (`startsOnDate`, `dayOfWeek`, `timeOfDay` — `GET /api/v1/matches`, ver `API.md`) interpreta `MatchOccurrence.StartsAt` (armazenado em UTC) no fuso fixo **America/São Paulo, offset -03:00**, sem horário de verão desde 2019 — Brasil é o único país atendido (ADR 0004, "single-tenant"), sem indício de outro fuso em nenhum documento. Janelas fixas do enum `MatchTimeOfDay` (hora local, `src/Modules/Matches/Application/ListMatchesUseCase.cs`):

| Janela | Intervalo (hora local) |
|---|---|
| `Manha` | `[05:00, 12:00)` |
| `Tarde` | `[12:00, 18:00)` |
| `Noite` | `>= 18:00` **OU** `< 05:00` (cruza a meia-noite) |

Uma ocorrência às 01:00 de sábado (hora local) conta como **"sábado" + "Noite"**, nunca "sexta à noite" — comportamento documentado, não é bug. `startsOnDate` é calculado como um intervalo UTC `[data 00:00 -03:00, data+1 00:00 -03:00)`; `dayOfWeek`/`timeOfDay` deslocam `StartsAt` por esse offset fixo (`AddHours(-3)`) antes de ler `.DayOfWeek`/`.Hour` — ver o comentário em `ListMatchesUseCase` sobre por que `EF.Functions.AtTimeZone` não é usado (não existe na API pública do Npgsql 10.0.0).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Lista de entidades (PRD §5, avaliada) | decidido | PRD + confirmação implícita na síntese do G3 | Base do schema | — |
| Sem entidade `MatchParticipant` separada | decidido (não criar sem necessidade) | Regra do catálogo: não criar entidade sem razão clara | Participante confirmado = reserva com estado Confirmada | — |
| Retenção: anonimizar em vez de excluir fisicamente | decidido | Rodada de fechamento (R8), 2026-12-04 | Define o fluxo de exclusão de conta | — |
| Processo de aplicar migration em produção | A DEFINIR | Não decidido | Afeta pipeline de CI/CD | Bruno |
| Prazo de retenção de notificações/reservas antigas | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
| Série recorrente = `Match` com N `MatchOccurrence`, padrão não persistido, sem migration (resolve a divergência da linha de `Match`, que citava "recorrência" sem coluna) | decidido e implementado, ADR 0016 (aceito) | Spec `0013-match-recurrence-creation`, 2026-12-10 (P-3, vetável) | A 0014 pode precisar do padrão; adicionar coluna é aditivo | Bruno (aceite do ADR) |
| Capacidade (`TotalCapacity`/`MinimumPlayers`) mora em `MatchOccurrence`, não em `Match` | decidido e implementado | ADR 0010, spec 0006, 2026-12-06 | Condiciona o desenho de reservas/waitlist | — |
| `ConfirmedCount` na ocorrência + `CHECK` + `MatchReservation` no módulo Reservations; índice único parcial (Pending/Confirmed) | implementado, ADR aceito | ADR 0013 (aceito), spec 0010, 2026-12-07 | Trava de capacidade; `availableSlots` real | — (ADR aceito) |
| Índices GiST (`MatchLocation.Coordinates`) e B-tree (`MatchOccurrence.StartsAt`) | decidido e implementado | Spec `0008-location-discovery-filters`, 2026-12-07 — texto anterior deste documento falava em índice "sobre a localização herdada de `Match`", corrigido para a entidade real | Habilita `IsWithinDistance`/raio e o filtro/ordenação por data | — |
| Transições de status da reserva por `UPDATE` condicional sob o lock; sem migration; `Pending` de partida encerrada permanece `Pending` | implementado, ADR 0014 aceito | Spec `0011-reservation-manual-review-cancellation`, 2026-12-07 | Completa o ciclo de vida sem mudar schema; a 0012 precisa tratar `Pending` órfão | — (ADR aceito, P-A/P-B/P-E vetáveis) |
| Spec 0012 sem tabela, coluna ou índice novo; leitura de `/me/reservations` por `UserId` sem índice dedicado (scan sequencial aceito no MVP, teto de 1.000 reservas) | decidido e implementado, ADR 0015 aceito | Spec `0012-my-matches`, 2026-12-10 | Revisitar com tráfego real: `IX_MatchReservations_UserId` e paginação em SQL | Bruno (aceite do ADR) |
| Cancelar ocorrência/série: `Occurrence.Status = Cancelled` com `Match` `Active`; `Match` `Cancelled` só quando todas as ocorrências cancelam; reservas e `ConfirmedCount` intactos; sem migration | decidido e implementado, ADR 0017 aceito | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 (P-4 a P-6, vetáveis no ADR) | Estado "data cancelada em série ativa" passa a existir em produção; leituras já o tratavam | Bruno (aceite do ADR) |
| Outbox de e-mail nas colunas `Email*` de `Notification` (`EmailStatus` 0-5, sem backfill, e-mail do destinatário nunca gravado, entregável = `Email != null && EmailConfirmed`), migration aditiva `AddNotificationEmailOutbox` | decidido e implementado (ADR 0020 aceito) | Spec `0019-email-notifications`, 2026-12-11 | Linhas legadas ficam `None`; anonimização futura deve deixar o placeholder não entregável | Bruno |
| `Notification` com payload só de ids, texto/link renderizados na leitura, FK `Restrict`, migration aditiva `AddNotifications`; notificações do titular podem ser apagadas na futura exclusão de conta; retenção continua A DEFINIR | decidido e implementado (código e testes concluídos; em implementação até o commit/PR); ADR 0019 aceito | Spec `0018-in-app-notifications`, 2026-12-11 (P-1, P-7 vetáveis no ADR) | Anonimização LGPD preservada sem tocar a tabela; a tabela cresce sem expurgo | Bruno (aceite do ADR; retenção) |
### `Reviews` (spec 0021, ADR 0025)

- **Campos:** `Id`, `OccurrenceId`, `AuthorId`, `OrganizerId` (desnormalizado do `Match` no momento da avaliação), `Rating` (`smallint`, check `CK_Reviews_Rating` 1–5), `Comment` (`varchar(500)`, nulo), `CreatedAt`, `UpdatedAt`.
- **Índices:** único `UX_Reviews_OccurrenceId_AuthorId` (uma avaliação por usuário por ocorrência; base do upsert atômico) e `IX_Reviews_OrganizerId` (médias e recebidas). Sem `INCLUDE`: os módulos não referenciam o provedor Npgsql.
- **FKs** (declaradas só em `CrossModuleRelationships.cs`, todas `Restrict`, pois usuário é anonimizado e nunca apagado): `AuthorId` e `OrganizerId → AspNetUsers`, `OccurrenceId → MatchOccurrences`.
- **LGPD:** o comentário é dado pessoal potencial. **Regra para a futura exclusão de conta (ainda não implementada):** na anonimização do usuário, o `Comment` de avaliações em que ele é **autor** ou **organizador** vira `NULL`; a nota permanece na média. O comentário não vai para log nem para resposta de erro.
- **Migration** aditiva `AddReviews` (tabela nova, sem backfill).
### `UserBadges` (spec 0023, ADR 0027)

`Id`, `UserId` (FK `Restrict` para `AspNetUsers`, declarada só no host), `BadgeId` (`varchar(50)`, id estável do catálogo em código), `UnlockedAt`. Índice único não parcial `UX_UserBadges_UserId_BadgeId` (garante um desbloqueio por usuário/emblema e sustenta o `ON CONFLICT` da concessão). O catálogo (nome, descrição, limite) **não** é persistido. Emblema é permanente: não há revogação.

- **LGPD (obrigação da futura anonimização/exclusão de conta, ainda não implementada):** apagar os `UserBadges` do titular; a FK `Restrict` bloqueia apagar o usuário enquanto houver linhas.
- **Migration** aditiva `AddUserBadges` (tabela nova, sem backfill).

### `Groups` e `GroupMembers` (spec 0024, ADR 0028)

- **`Groups`:** `Id`, `Name` (≤ 60), `CreatorId`, `CreatedAt`. **`GroupMembers`:** `Id` (opaco, exposto na API), `GroupId` (FK `Cascade`), `UserId`, `Role` (Member/Creator), `Status` (Invited/Member), `CreatedAt`. Índice único `UX_GroupMembers_GroupId_UserId` (defesa final contra duplicidade).
- **FKs** só no host (`CrossModuleRelationships`): `Groups.CreatorId` e `GroupMembers.UserId → AspNetUsers`, `Restrict`.
- **Limites:** 50 por grupo (membros + convites pendentes), 10 grupos criados por usuário. Convites **não expiram**.
- **LGPD (obrigação da futura anonimização/exclusão de conta, ainda não implementada):** remover os `GroupMembers` do titular, excluir os grupos que ele criou e excluí-lo da busca por nome (`FullName`).
- **Migration** aditiva `AddGroups` (tabelas novas, sem backfill).

### `ChatMessages` e `ChatReadStates` (spec 0026, ADR 0030)

- **`ChatMessages`:** `Id` (`bigint` identity, cursor de paginação/polling), `OccurrenceId`, `AuthorId`, `Text` (`varchar(2000)`, **nulo = mensagem removida**), `CreatedAt`. Índices `(OccurrenceId, Id)` e `AuthorId`. **`ChatReadStates`:** PK `(OccurrenceId, UserId)`, `NoticePending`, `LastSeenAt`, `UpdatedAt`; índice `UserId`.
- **FKs** só no host (`CrossModuleRelationships`): `OccurrenceId → MatchOccurrences` `Cascade` (o histórico some com a ocorrência); `AuthorId`/`UserId → AspNetUsers` `Restrict` (usuário é anonimizado, nunca apagado).
- **Retenção:** sem purga nesta spec; o histórico vive enquanto a ocorrência existir.
- **LGPD (obrigação da futura anonimização/exclusão de conta, ainda não implementada):** o texto é dado pessoal potencial. Ao anonimizar o titular, **gravar `Text = NULL`** nas mensagens dele (o autor passa a "Participante" e a leitura mostra "mensagem removida") e apagar os `ChatReadStates` dele; a FK `Restrict` bloqueia apagar o usuário enquanto houver linhas.
- **Migration** aditiva `AddChat` (tabelas novas, sem backfill). O `Down` apaga as mensagens.

### `Conversations`, `ConversationMessages`, `ConversationReadStates`, `UserBlocks` e `UserReports` (spec 0027, ADR 0031)

- **`Conversations`:** `Id`, `UserLowId`/`UserHighId` (par ordenado pela ordem do `uuid` do Postgres; `CHECK UserLowId < UserHighId`; índice único do par), `CreatedById`, `CreatedAt`, `LastMessageAt` (nulo = vazia). **`ConversationMessages`:** `Id` (`bigint`, cursor), `ConversationId`, `AuthorId`, `Text` (`varchar(2000)`, nulo = removida), `CreatedAt`. **`ConversationReadStates`:** PK `(ConversationId, UserId)`, `NoticePending`, `LastSeenAt`, `LastReadMessageId` (só avança), `UpdatedAt`. **`UserBlocks`:** PK `(BlockerId, BlockedId)`, `CreatedAt`. **`UserReports`:** `Id`, `ReporterId`, `ReportedUserId`, `TargetType`, `ConversationId` (sem FK), `Reason` (≤ 500), `EvidenceJson` (`jsonb`: ≤ 20 mensagens `{author:"reporter"|"reported", text, createdAt}`, sem nomes nem ids), `CreatedAt`.
- **FKs (só no host):** `Restrict` para `AspNetUsers`; mensagens e estados em `Cascade` para `Conversations`; `UserReports` sem FK para a conversa (a evidência sobrevive).
- **LGPD (obrigação da futura exclusão de conta, ainda não implementada):** gravar `Text = NULL` nas mensagens do titular, apagar `ConversationReadStates` e `UserBlocks` dele. A **evidência das denúncias é retida**; **prazo de retenção: A DEFINIR (Bruno)** — bloqueante para a spec de exclusão de conta e para o lançamento com usuários reais.
- **Migration** aditiva `AddDirectMessages` (cinco tabelas, sem backfill). O `Down` apaga as tabelas.

### Estatísticas de jogador: sem persistência (spec 0022, ADR 0026)

Nenhuma tabela, coluna ou migration: as estatísticas são calculadas na leitura a partir de `MatchReservation` (`Confirmed`) e de `Match`/`MatchOccurrence` (categoria, nível, organizador, `EndsAt`, status), por contratos em `Shared`. Não há retenção própria: o dado deriva do histórico de reservas.

### Outbox de push e `PushSubscriptions` (spec 0020, ADR 0024)

- **`Notifications`** ganha `PushStatus` (`smallint`, 0 None, 1 Pending, 2 Sending, 3 Sent, 4 Skipped, 5 Failed; padrão 0, sem backfill: linhas legadas ficam `None`), `PushAttempts` (`smallint`), `PushClaimedAt`, `PushNextAttemptAt`, `PushSentAt`, e o índice parcial `IX_Notifications_PushOutbox` (`WHERE "PushStatus" IN (1, 2)`). O publisher e o job de lembrete gravam `Pending`.
- **`PushSubscriptions`:** `Id`, `UserId`, `Endpoint` (≤ 2048, índice único `UX_PushSubscriptions_Endpoint`), `P256dh`, `Auth`, `CreatedAt`, `LastSeenAt`; índice `(UserId, LastSeenAt)`. FK `UserId → AspNetUsers` com `Cascade` só no host (`CrossModuleRelationships`), exceção justificada. Teto de 10 por usuário. **Retenção:** a assinatura vive até o usuário desativar, o serviço de push responder `404/410`, o logout ou a anonimização (a rotina futura deve apagá-las). Migration aditiva `AddPushNotifications`.

