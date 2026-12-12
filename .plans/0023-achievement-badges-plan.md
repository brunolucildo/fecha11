# Plano — Emblemas de conquista

- **Status:** rascunho (aguarda validação do Advisor e aprovação de Bruno)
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
| 1 | Módulo `Achievements`: entidade, migration `AddUserBadges`, FK no host, catálogo, `IPlayerStatisticsReader`, `EvaluateBadgesUseCase`, `GET /api/v1/me/badges`, rate limit, ADR 0027 | R1–R4 | Integração Postgres real: catálogo (8, ids únicos), concessão de cada emblema no limite exato e um abaixo, não duplica em duas chamadas e em chamadas paralelas, permanece após cancelamento retroativo, vazio = 8 bloqueados, 401/403/429, resposta sem ids de terceiros | pendente |
| 2 | Notificação `BadgeUnlocked`: tipo, concessão+notificação atômicas, feed, push e e-mail por tipo | R5 | Integração: notificação criada uma vez por emblema novo e nenhuma na segunda chamada; falha de concorrência não duplica; texto/link nos três canais; tipo desconhecido segue com texto genérico | pendente |
| 3 | Front: `lib/badges.ts`, `Badges` em `/perfil` (carregando/erro isolado com retry/catálogo com bloqueados visíveis), link do feed para `/perfil` | R4 | Vitest dos estados | pendente |
| 4 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + gates finais | todos | E2E: perfil novo mostra 8 bloqueados; joga uma partida (dev `move-to-past`) → "1ª partida" desbloqueada e notificação no sino | pendente |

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
