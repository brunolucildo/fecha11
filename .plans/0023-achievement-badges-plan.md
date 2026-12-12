# Plano — Emblemas de conquista

- **Status:** concluído (2026-12-12). Bruno aprovou e autorizou seguir sem pausas; A5 decidida: uma notificação agregada por abertura do perfil. ADR 0027 `proposto`; PR só quando Bruno pedir.
- **Slug:** achievement-badges
- **Spec:** `.specs/0023-achievement-badges.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0023-achievement-badges` (a partir da `main` em `8a9855c`, com 0021 e 0022 já mescladas)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante continua parando tudo.

## Contexto

- As estatísticas (0022) são derivadas na leitura (`PlayerStatisticsUseCase`, módulo Reservations); um jogo só "acontece" quando a ocorrência termina, e não existe evento nesse instante.
- O feed de notificações (0018) tem 9 tipos, todos centrados em partida; o publicador (`INotificationPublisher.Publish`) só adiciona ao `DbContext` (o chamador faz `SaveChanges`, então a notificação é transacional com a mudança). E-mail e push saem por outbox na própria `Notification` (0019/0020), com texto por tipo.
- Escopo da spec é proposta; as decisões abaixo são de Bruno.

## Decisões de Bruno (quiz de 2026-12-12)

- **Catálogo (8):** `FirstMatch` (1 jogo), `FiveMatches` (5 jogos), `TenMatches` (10), `TwentyFiveMatches` (25), `FirstOrganized` (1 partida organizada), `FiveOrganized` (5), `Streak3` (sequência de 3), `Streak10` (sequência de 10). Critérios sobre `totalPlayed`, `organized` e `longestStreak` da 0022.
- **Gatilho:** só ao abrir o perfil — `GET /api/v1/me/badges` avalia e concede o que faltar; sem job.
- **Permanência:** emblema desbloqueado fica para sempre (cancelamento retroativo de data não revoga).
- **Notificação (R5):** implementar, como novo tipo `BadgeUnlocked`.
- **Visibilidade:** só os emblemas do próprio usuário (sem perfil público; não há endpoint por id).

## Requisitos

R1 catálogo fixo no código (id estável, nome, descrição, ícone, critério); R2 concessão automática na avaliação; R3 nunca duplica (índice único `(UserId, BadgeId)`); R4 catálogo completo na tela, bloqueados visíveis; R5 notificação do novo emblema. Resposta: `{ items: [{ id, name, description, icon, unlocked, unlockedAt }] }` na ordem do catálogo.

## Decisões técnicas e premissas

- **D1 — Novo módulo `Achievements`** (10º; só `Shared`): `UserBadge` (`Id`, `UserId`, `BadgeId varchar(50)`, `UnlockedAt`), índice único `UX_UserBadges_UserId_BadgeId`, FK `UserId → AspNetUsers` `Restrict` só em `CrossModuleRelationships.cs`, migration aditiva `AddUserBadges`. Mesmo checklist de registro do módulo `Reviews` (csproj, `Fecha11.slnx`, `Api.csproj`, `AddApplicationPart`, `AddAchievementsModule`, `ApplyConfigurationsFromAssembly`, rate limiter, limpeza dos testes).
- **D2 — Estatística por contrato:** `Shared/Contracts/Reservations/IPlayerStatisticsReader.GetAsync(userId)` → `PlayerStatisticsSnapshot(TotalPlayed, Organized, LongestStreak)`, implementado em Reservations por cima de `PlayerStatisticsUseCase` (reaproveita a consulta, sem recalcular por outro caminho).
- **D3 — Avaliação (`EvaluateBadgesUseCase`):** lê o snapshot, compara com o catálogo, carrega os `UserBadge` do usuário, cria os faltantes (`UnlockedAt = TimeProvider`) e, para cada novo, `INotificationPublisher.Publish(BadgeUnlocked)` **no mesmo `SaveChanges`** (concessão e notificação atômicas). Se o `SaveChanges` falhar por violação do índice único (duas requisições concorrentes), tudo da tentativa é descartado (nada de notificação duplicada), recarrega e devolve o estado atual. Só avalia critérios ainda não concedidos.
- **D4 — `GET` com efeito colateral:** `GET /api/v1/me/badges` concede e pode notificar (idempotente: a segunda chamada não muda nada). Registrado no ADR como decisão consciente do gatilho "ao abrir o perfil".
- **D5 — Notificação `BadgeUnlocked`:** novo tipo em `NotificationTypes`; dado `badgeId` e `badgeName` no payload (`NotificationDataKeys`; o nome vem do catálogo no momento da concessão, já que Notifications não referencia Achievements); sem `MatchId`; link `/perfil`; texto no feed, push e e-mail por tipo, sem dado de terceiro. Ajustar o `NotificationContentResolver`/renderers que hoje assumem partida.
- **D6 — Rate limit:** política `Badges` própria (`RateLimiting:Badges:PermitLimit`, padrão 30/min por usuário), pois a avaliação custa a agregação da 0022.
- **D7 — Erro não trava o perfil (spec §5):** a seção "Emblemas" falha isolada, com "tentar de novo".
- **D8 — ADR 0027:** módulo `Achievements`, concessão ao abrir o perfil, permanência e novo tipo de notificação.
- **P1 (premissa):** sem "progresso" (ex.: 3/5) nesta spec; só conquistado/bloqueado.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Achievements`: entidade, migration `AddUserBadges`, FK no host, catálogo, `IPlayerStatisticsReader`, `EvaluateBadgesUseCase`, `GET /api/v1/me/badges`, rate limit, ADR 0027 | R1–R4 | Integração Postgres real: catálogo (8, ids únicos), concessão de cada emblema no limite exato e um abaixo, não duplica em duas chamadas e em chamadas paralelas, permanece após cancelamento retroativo, vazio = 8 bloqueados, 401/403/429, resposta sem ids de terceiros | concluída (9/9 testes `MyBadgesTests`; migration aplicada; ADR 0027 proposto) |
| 2 | Notificação `BadgeUnlocked`: tipo, concessão+notificação atômicas, feed, push e e-mail por tipo | R5 | Integração: notificação criada uma vez por emblema novo e nenhuma na segunda chamada; falha de concorrência não duplica; texto/link nos três canais; tipo desconhecido segue com texto genérico | concluída (5 testes `BadgeNotificationTests`: 1 emblema, N agregado + posterior, paralelo, atomicidade, push/e-mail/id desconhecido) |
| 3 | Front: `lib/badges.ts`, `Badges` em `/perfil` (carregando/erro isolado com retry/catálogo com bloqueados visíveis), link do feed para `/perfil` | R4 | Vitest dos estados | concluída (Vitest 814/814, 5 novos em `tests/badges.test.tsx`; lint e tsc ok) |
| 4 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + gates finais | todos | E2E: perfil novo mostra 8 bloqueados; joga uma partida (dev `move-to-past`) → "1ª partida" desbloqueada e notificação no sino | concluída (E2E `achievement-badges.spec.ts` 4/4; docs atualizados; gates finais abaixo) |

## Testes

Integração com Postgres real; estatísticas montadas por fixtures (ocorrências passadas, reservas `Confirmed`, séries). Vitest dos estados. E2E Playwright.

## Riscos e rollback

- Migration aditiva (tabela nova); rollback = reverter código (`Down` destrutivo só após uso real). Aplicar em produção antes do deploy.
- Custo: cada abertura do perfil roda a agregação da 0022; mitigado pelo rate limit e por avaliar só quando faltam emblemas. Se pesar, guardar o último snapshot (futuro).
- Notificação em tipo sem partida pode quebrar suposições dos renderers/jobs de e-mail e push (`MatchReminder` filtra por tipo; resolvers assumem `MatchId`): cobrir nos testes da fatia 2.
- Concessão só acontece quando o usuário abre o perfil: emblema e aviso podem atrasar (decisão de Bruno).

## Critério de pronto

Gates de `QA.md` verdes (back, front, E2E); ADR 0027 registrado (`proposto`); docs atualizadas; spec e plano com status final.

## Perguntas abertas

Nenhuma bloqueante. Premissa P1 (sem progresso).

## Revisão do Advisor (prevalece sobre o texto acima)

Veredito: APROVADO COM AJUSTES. Sem pendência bloqueante para a fatia 1; uma decisão de produto (A5) antes da fatia 2.

- **A1 — Bug no publicador (fatia 2):** `NotificationPublisher.IsPendingDuplicate` (`NotificationPublisher.cs:51-61`) compara destinatário + tipo + `MatchId` + `OccurrenceId`; para `BadgeUnlocked` ambos são nulos e, com dois emblemas no mesmo `SaveChanges`, só a primeira notificação seria gravada. Incluir `badgeId` na chave de duplicata (ou publicar uma só por avaliação, ver A5). Teste com 2+ emblemas na mesma chamada.
- **A2 — Concorrência (substitui D3):** dentro de `BeginTransactionAsync`: `INSERT INTO "UserBadges" … ON CONFLICT ("UserId","BadgeId") DO NOTHING RETURNING "BadgeId"`; `Publish` só para os ids devolvidos; `SaveChangesAsync`; `Commit`. A transação explícita é obrigatória (sem ela o INSERT confirma sozinho e o emblema pode ficar sem notificação). Teste de chamadas paralelas já na fatia 1 (uma linha por emblema, notificação uma vez).
- **A3 — Contrato de `NotificationRequest`** ("só ids, nomes resolvidos na leitura"): **não gravar `badgeName`**. Gravar só `badgeId` (nova chave em `NotificationDataKeys`); o nome sai de um novo contrato `Shared/Contracts/Achievements/IBadgeCatalogLookup`, implementado em Achievements (padrão do `IOrganizerRatingLookup`); `badgeId` desconhecido cai no texto genérico. Substitui D5.
- **A4 — Renderers (fatia 2):** `ResolvedNotification` ganha `BadgeName?`; `BuildLink`/`IsKnownType` incluem `BadgeUnlocked` → `/perfil`; feed "Você conquistou o emblema {nome}"; push título "Novo emblema", corpo "Você conquistou: {nome}."; e-mail com assunto/corpo equivalentes e CTA "Ver meus emblemas" (sem dado de terceiro nem nome de partida). Sem esses ramos o e-mail/push voltam `null` e o job marca `Skipped`. Testes: tipo desconhecido e `badgeId` desconhecido seguem genéricos.
- **A5 — Notificação em lote (decidido por Bruno):** **uma notificação por avaliação**: com 1 emblema novo, "Você conquistou o emblema X" (`badgeId` no payload); com N>1 de uma vez, "Você conquistou N emblemas" (`badgeCount` no payload, sem `badgeId`). Evita até 8 avisos/e-mails/pushes no primeiro acesso e contorna o bug A1 (uma só notificação por chamada).
- **A6 — GET mantido:** idempotente, só afeta o próprio usuário, bearer evita CSRF; exigir `Cache-Control: no-store` (como `PlayerStatisticsController.cs:30`) e registrar no ADR 0027.
- **A7 — Spec desatualizada:** §7.3 ("não recalculando do zero") e §9 ("só os critérios relevantes ao evento") conflitam com D3/D4; registrar a decisão de Bruno em §12 da spec (feito nesta revisão).
- **A8 — LGPD:** comentário em `CrossModuleRelationships.cs` (como `PushSubscriptions`), `DATA.md` e `SECURITY.md`: a futura anonimização apaga os `UserBadges` do titular; retenção enquanto a conta existir. Rate limit 30/min.
- **A9 — Textos dos critérios:** sequência = "N jogos seguidos da mesma partida recorrente" (partida avulsa nunca passa de 1); organizada = "partida organizada **realizada**" (só conta com ocorrência já encerrada e ativa).
- **A10 — Checklist de registro:** `Fecha11.slnx`, `Api.csproj` (ProjectReference), `Program.cs` (`using`, `AddApplicationPart`, `AddAchievementsModule`, `RateLimiting:Badges:PermitLimit` + policy), `Fecha11DbContext` (`ApplyConfigurationsFromAssembly`), `CrossModuleRelationships`, migration + snapshot, contratos `IPlayerStatisticsReader` e `IBadgeCatalogLookup`, e limpeza dos testes: apagar `UserBadge` em `RegistrationTestCleanup.DeleteUsersAsync` (`RegistrationTestSupport.cs:102-109`), ao lado de Notifications (a FK `Restrict` quebraria a limpeza de todas as suítes).
- **A11 — Fatias:** ordem mantida. Fatia 1 já com transação + `ON CONFLICT` e teste paralelo; A1/A3/A4 na fatia 2. No E2E (fatia 4), usuário novo por teste (rate limit; avaliação dispara ao carregar o perfil).

## Gates finais (2026-12-12)

- Backend: `dotnet test Fecha11.slnx` 1131/1131 após a fatia 1; após a fatia 2, `MyBadgesTests`+`BadgeNotificationTests` 14/14 e `Notifications` 180/180; `dotnet format Fecha11.slnx --verify-no-changes` ok.
- Front: `npm run lint` e `tsc --noEmit` ok; Vitest 814/814; `npm run build` ok.
- E2E Playwright: `achievement-badges.spec.ts` 4/4; regressão `player-statistics`, `notifications`, `match-reviews` ok; `profile-preferences` 3/3 isolado (o primeiro teste falha na partida a frio sob 2 workers, flaky já conhecido).
