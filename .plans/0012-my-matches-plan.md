# Plano — My Matches

- **Status:** concluído — mesclado na `main` (PR #20); histórico anterior: em implementação (código e testes concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados)
- **Slug:** my-matches
- **Nota (2026-12-11):** a exclusão de `Waitlisted` em `/me/reservations` vale só para a espera **ativa**; com a spec 0017 (ADR 0018), quem sai da fila vira `Cancelled` e aparece em Canceladas (`reason: Cancelled`).
- **Spec:** `.specs/0012-my-matches.md`
- **Data:** 2026-12-07
- **Branch:** `feat/0012-my-matches`, criada de `main` em `6bb1c46` (0011 já mesclada, PR #19). PR com base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como na 0010/0011.

## Contexto

0006 cria partidas, 0010/0011 criam e gerenciam reservas (`Pending`, `Confirmed`, `Rejected`, `Cancelled`, `Removed`; `Confirmed` consome vaga). Falta a visão do usuário: o que ele participa e o que organiza. A spec é só leitura e navegação (nenhuma ação nova, sem migration).

## Objetivo

Duas listas autenticadas e isoladas por usuário: **Minhas Participações** (por reserva) e **Minhas Organizadas** (por partida), cada uma dividida em subseções, mais a tela "Minhas Partidas" no front.

## Não-objetivos

Qualquer ação de reserva nova, notificações, edição, lista de espera, recorrência. A lista de participantes confirmados por partida (escopo textual da spec) já existe no painel do organizador da 0011; aqui a lista mostra só contagens e navega até ele (R5/R7).

## Usuários e permissões

Usuário autenticado com e-mail verificado (policy `EmailVerified`, como o restante). Cada endpoint filtra sempre por `UserId` do claim (reservas do usuário; partidas com `OrganizerId` do usuário). Nunca aceita `userId` por parâmetro. `401` sem token; `403 email-not-verified`.

## Requisitos e regras desta implementação

Unidade de cada item: **ocorrência** (hoje uma por partida; a 0013 trará mais).

**Participações — `GET /api/v1/me/reservations?section=confirmed|pending|history|cancelled&page=&pageSize=`** (padrão `confirmed`; valor inválido `400`). "Aberta" = partida `Active`, ocorrência `Active` e `StartsAt > agora`. Classificação (cada reserva cai em exatamente uma seção):

| Seção | Regra | Ordem |
|---|---|---|
| `confirmed` (R1) | reserva `Confirmed` e ocorrência aberta | `StartsAt` ascendente |
| `pending` (R2) | reserva `Pending` e ocorrência aberta | `StartsAt` ascendente |
| `history` (R3) | reserva `Confirmed`, partida e ocorrência `Active` e `StartsAt <= agora` | `StartsAt` descendente |
| `cancelled` (R4) | reserva `Cancelled`, `Rejected` ou `Removed`; **ou** (premissa P-A) reserva `Pending`/`Confirmed` cuja partida ou ocorrência foi cancelada; **ou** (P-B) reserva `Pending` cuja ocorrência já passou | `UpdatedAt` descendente |

Item: `{ reservationId, status, reason, matchId, occurrenceId, matchName, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, isOrganizer, availableSlots, totalCapacity }`; `reason` só na seção `cancelled`: `Cancelled|Rejected|Removed|MatchCancelled|Expired`. Sem endereço, coordenadas, `userId`, nome ou dado de terceiros. `Waitlisted` (P1) é ignorado (não existe fluxo que o gere).

**Organizadas — `GET /api/v1/me/matches?section=active|past&page=&pageSize=`** (padrão `active`; inválido `400`): `active` (R5): partida `Active`, ocorrência `Active`, futura, ordem `StartsAt` ascendente. `past` (R6): o resto (ocorrência passada **ou** partida/ocorrência cancelada), ordem `StartsAt` descendente. Item: `{ matchId, occurrenceId, name, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, totalCapacity, confirmedCount, availableSlots, pendingCount }`; `pendingCount` = reservas `Pending` da ocorrência; `confirmedCount` = coluna `ConfirmedCount` (inclui o organizador, como em toda a 0010).

Paginação `page`/`pageSize` (padrão 20, máx. 50, `page` limitado a 10.000, normalização como `GET /matches` e a lista da 0011), resposta `{ items, page, pageSize, hasNextPage }` (sem `totalCount`), ordem estável com desempate por `Id`. Seção vazia: `200` com `items: []`.

R7: o card da organizada leva a `/matches/{id}` (detalhes, onde está o painel do organizador da 0011); quando `pendingCount > 0` o link vai com `#pedidos` e o painel abre na aba "Pedidos pendentes". R8: isolamento garantido por filtrar sempre pelo claim, com teste de dois usuários.

## Contratos de dados

Sem tabela, coluna ou migration. Fronteira de módulos (nenhum referencia entidade do outro): `Reservations` não lê `MatchOccurrence`/`Match`; `Matches` não lê `MatchReservation`. Contratos novos em `src/Shared/Contracts`:

- `IOccurrenceSummaryLookup.GetAsync(IReadOnlyCollection<Guid> occurrenceIds)` → dicionário `OccurrenceSummary` (implementado em Matches): `matchId, name, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, totalCapacity, confirmedCount, organizerId`. Usado pelo `/me/reservations`.
- `IOccurrencePendingCountLookup.GetPendingCountsAsync(IReadOnlyCollection<Guid> occurrenceIds)` → dicionário id → contagem (implementado em Reservations). Usado pelo `/me/matches`.

Estratégia do `/me/reservations`: Reservations filtra as reservas do usuário **apenas por status** na consulta (índice `(OccurrenceId, Status)`; precisa índice por `UserId`? o índice único parcial `(UserId, OccurrenceId)` só cobre ativas; ver Riscos), obtém os resumos de ocorrência por lote e classifica/ordena/pagina em memória por seção. Como a classificação depende de dados de Matches (data/status), a paginação por seção é em memória sobre o conjunto de reservas **do usuário** (limitado por usuário; premissa de escala pequena do MVP, `ARCHITECTURE.md`), com teto de segurança de 1.000 reservas lidas por requisição. Para `/me/matches`, Matches filtra por `OrganizerId` + seção direto no SQL, pagina no banco e consulta as contagens de pendentes por lote só para a página.

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Unidade de listagem = ocorrência | decidido | Uma por partida hoje; compatível com a 0013 |
| P-A: reserva ativa de partida/ocorrência cancelada aparece em `cancelled` com `reason: MatchCancelled` | premissa não confirmada, vetável | Spec não cobre a combinação; só afeta onde o item aparece; reversível |
| P-B: `Pending` de ocorrência passada aparece em `cancelled` com `reason: Expired` | premissa não confirmada, vetável | Fecha a lacuna deixada pela 0011 (P-B); reversível |
| P-C: histórico só com `Confirmed` e partida não cancelada | decidido pela spec (R3) | |
| P-D: paginação por seção no padrão do projeto (premissa da spec §11) | decidido | |
| P-E: sem totalCount | igual à lista da 0011 | |
| Cancelada que o organizador cancelou vs. rejeitada | `reason` distingue | |
| Sem rate limit | igual à 0010 | |

## Abordagem

1. Contratos em `/Shared` + implementações (`OccurrenceSummaryLookup` em Matches; `OccurrencePendingCountLookup` em Reservations) com `AsNoTracking`.
2. `ListMyReservationsUseCase` (Reservations) e `GET /api/v1/me/reservations` (controller de Reservations; `AddApplicationPart` já existe).
3. `ListMyMatchesUseCase` (Matches) e `GET /api/v1/me/matches` (controller de Matches).
4. Front: página `/minhas-partidas` com abas Participações/Organizadas, subseções com skeleton, estado vazio dedicado, erro com "Tentar novamente", "Carregar mais"; card reutilizando o visual do `match-card`; link no menu/entrada principal autenticada; `#pedidos` abre a aba de pendentes no painel (ajuste mínimo no painel/detalhes da 0011).
5. Docs, ADR 0015 e mapa do épico (última spec do épico `p0-core-mvp`: marcar o épico como implementado).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: contratos + `GET /me/reservations` | R1–R4, R8 | Integração: cada seção (todos os estados e combinações de P-A/P-B), ordem, paginação, vazio, `400` seção inválida, `401/403`, isolamento entre dois usuários, JSON bruto sem dado de terceiros | concluída — 531 testes verdes (38 novos em MyReservationsTests), format só 5 WHITESPACE pré-existentes, banco de teste vazio; fronteira StartsAt==now e cap de 1000 não cobertos |
| 2 | Back: `GET /me/matches` + contagem de pendentes | R5–R8 | Integração: `active`/`past`, `pendingCount`/`confirmedCount` corretos após aprovar/rejeitar/cancelar, ordem, paginação, vazio, isolamento (organizador B não vê as de A), partida cancelada em `past` | concluída — 557 testes verdes (26 novos em MyMatchesTests), format só 5 WHITESPACE pré-existentes, banco vazio |
| 3 | Front: `/minhas-partidas` e navegação | R1–R8 (UI) | Vitest (abas, subseções, skeleton, vazio por subseção, erro/retry, "Carregar mais", links); E2E Playwright: criar partida, solicitar vaga com outro usuário, ver nas seções certas, aprovar e ver mudar, navegar para detalhes/`#pedidos` | concluída — Vitest 326 verdes (30 novos), lint+tsc ok, build ok; E2E 47/47 verdes por arquivo (Postgres temporário na 5440, pois a 5432 está com container alheio); suíte completa em paralelo/serial mostra só o flake pré-existente de confirmar-email (QA.md) |
| 4 | Docs + ADR 0015 + mapa do épico | — | revisão final do Advisor; gates completos | concluída (documentação) — ADR `.adrs/0015-minhas-partidas-leitura-agregada-entre-modulos.md` (`proposto`) e `.adrs/README.md`; `.docs/{API,ARCHITECTURE,DATA,SECURITY,QA,TESTING,DESIGN_SYSTEM}.md`; mapa `.plans/p0-core-mvp-breakdown.md` (0012 implementada, épico com as 12 specs implementadas); `.specs/0012-my-matches.md` (status e refinamento) |

## Arquivos previstos

`src/Shared/Contracts/{Matches/IOccurrenceSummaryLookup.cs, Reservations/IOccurrencePendingCountLookup.cs}`; `src/Modules/Matches/Application/{OccurrenceSummaryLookup,ListMyMatchesUseCase}.cs` e `Presentation/Controllers/MatchesController.cs` (ou controller `me` próprio, conforme o padrão existente em `/me/profile`); `src/Modules/Reservations/Application/{OccurrencePendingCountLookup,ListMyReservationsUseCase}.cs` e controller; `*ModuleExtensions.cs` (DI); testes em `src/Tests/Fecha11.Api.Tests/`; `web/app/minhas-partidas/*`, componentes novos, ajuste no menu e no painel da 0011; `web/tests`, `web/e2e`; `.docs/{API,ARCHITECTURE,DATA,SECURITY,QA,TESTING,DESIGN}.md` conforme pertinente, `.adrs/0015-*.md`.

## Testes

Banco de teste: sempre `fecha11_test0008` vazio (`ConnectionStrings__Fecha11Db`), nunca `fecha11_dev`; Docker/`fecha11-postgres` de pé; limpar (`TRUNCATE "AspNetUsers" CASCADE`, só nesse banco) antes de cada `dotnet test` se um E2E tiver rodado. E2E Playwright: porta 3000 pode estar ocupada por processo alheio (não encerrar processos que não são meus); se estiver, registrar a ressalva.

## Riscos e rollback

- Classificação em memória depende de um teto de 1.000 reservas lidas por usuário (MVP). Usuário acima do teto veria lista truncada: registrar no ADR e em `QA.md`; alternativa futura: consulta única com join via view/projeção. Sem migration, rollback é reverter o código.
- Consulta por `UserId` sem índice dedicado para reservas inativas: aceitável na escala do MVP; revisitar com tráfego real (spec §9).

## Critério de pronto

Critérios de aceite da spec atendidos; gates de `QA.md` verdes (flakes conhecidas registradas, não mascaradas); ADR 0015 `proposto`; PR aberta sem merge.

## Perguntas abertas

Nenhuma bloqueante. P-A e P-B seguem como premissas vetáveis pelo Bruno (registradas na PR).

## Revisão do Advisor (2026-12-07) — APROVADO COM AJUSTES, incorporados

Sem pendência bloqueante (RULES §8): P-A/P-B/P-C/P-F só decidem em que seção um item aparece; nada apaga ou altera dado; reversível só com código.

- **I1 — classificação de `/me/reservations`, tabela de decisão em ordem de prioridade (cada linha com teste):** (1) `Waitlisted` excluída na consulta; (2) `Rejected`/`Cancelled`/`Removed` → `cancelled` com `reason` = status da reserva (o status da reserva vence); (3) `Pending`/`Confirmed` com partida ou ocorrência `Cancelled` → `cancelled`/`MatchCancelled`; (4) `Confirmed` aberta → `confirmed`; `Confirmed` com `StartsAt <= now` → `history`; (5) `Pending` aberta → `pending`; `Pending` passada → `cancelled`/`Expired`. Ocorrência ausente no lookup → descartada sem erro. `now` = um único `TimeProvider.GetUtcNow()` por requisição, no use case. Testar a fronteira `StartsAt == now`.
- **I2:** P-C vira premissa vetável: `Confirmed` passada de partida cancelada vai para `cancelled`/`MatchCancelled`, não para `history`.
- **I3 (P-F, vetável):** em `cancelled`, só a reserva terminal mais recente de cada ocorrência (por `UpdatedAt`, desempate por `Id`), e nenhuma se o usuário tem reserva ativa (`Pending`/`Confirmed`) nessa ocorrência (mesma lógica de `myLastOutcome`). Teste: cancelar, pedir de novo, ser confirmado → só em `confirmed`.
- **I4 — leitura:** manter paginação em memória (respeita fronteiras). Reservations lê só a projeção `(Id, OccurrenceId, Status, CreatedAt, UpdatedAt)` com `UserId = @u AND Status <> 'Waitlisted'`, ordenada por `CreatedAt DESC, Id DESC` com `Take(cap + 1)` (cap = 1.000); acima do teto: log `Warning` sem PII e o corte atinge só as reservas mais antigas. Resumos de ocorrência em UMA consulta por lote (join `Match` + `MatchLocation`, `Id = ANY(@ids)`). **Sem migration:** a consulta por `UserId` sem índice dedicado é scan sequencial aceito na escala do MVP; registrar no ADR 0015 (e `IX_MatchReservations_UserId` + paginar em SQL via Matches como evolução). O texto anterior ("índice `(OccurrenceId, Status)`") está errado e fica substituído por este.
- **I5:** `cancelled` ordenada por `StartsAt` descendente, desempate por `ReservationId` (não por `UpdatedAt`).
- **I6:** `pendingCount` só é calculado/exposto em `active`; em `past` vem `0` e o front não oferece `#pedidos`. Documentar em `API.md`.
- **I7:** navegar a partir de item `MatchCancelled`/organizada cancelada leva à tela "partida cancelada" (`GET /matches/{id}` devolve `410`): comportamento esperado, coberto no Vitest; o organizador não vê a lista de confirmados nesse caso (coerente com a 0011).
- **I8 — `#pedidos`:** `id="pedidos"` na `<section>` do painel (`OrganizerReservationsPanel` já abre na aba Pending); em `match-details-view.tsx`, efeito que, com `state.kind === "loaded" && match.isOrganizer && window.location.hash === "#pedidos"`, chama `scrollIntoView` uma vez e foca o título do painel (`tabIndex={-1}`); Vitest em `match-details-reservation-review.test.tsx`.
- **I9 — entrada na tela:** link "Minhas partidas" em `app/perfil/page.tsx` (junto dos existentes) e no cabeçalho de `/explorar`; anônimo → `/login?redirect=/minhas-partidas` (padrão de `match-details-view.tsx`); teste. A navegação inferior do `DESIGN.md` segue fora do escopo (dívida registrada em `QA.md`).
- **I10 — E2E:** `reuseExistingServer` reutilizaria um servidor alheio na porta 3000/5047 e o resultado não valeria. Antes do E2E: conferir que a porta responde o Fecha11 (`/health`) e a 5047 (`/api/v1/health`); como a 3000 está ocupada por processo alheio, **parametrizar a porta** (`E2E_WEB_PORT`, padrão 3000, em `baseURL`, `webServer.url`, comando `next dev -p`, `FRONTEND_URL`/`SITE_URL`/`NEXT_PUBLIC_API_URL` do `webServer` e nos `localhost:3000` fixos dos specs); mudança só de configuração/testes, registrada em `QA.md`. Nunca encerrar processo alheio.
- **N1:** `section` em PascalCase exato como o resto do projeto (`Confirmed|Pending|History|Cancelled`; `Active|Past`), parse como string no controller com `ModelState` e mensagem em PT (não bind direto de enum); vazio/ausente → padrão. **N2:** testar `section=xyz` com usuário não verificado → `403`.
- **N3:** records de resposta separados dos internos; JSON bruto sem `organizerId`, `userId`, `street`, `zipCode`, `latitude`/`longitude`, `neighborhood`, `displayName`; isolamento também no inverso (B com reserva na partida de A aparece só nas contagens de A; a reserva de B nunca em `/me/reservations` de A).
- **N4:** `confirmedCount` inclui o organizador; card mostra "X/Y confirmados" (como o detalhe) e selo "Você organiza" nas Participações do organizador (`isOrganizer`).
- **N5:** recorrência (0013) → registrar no ADR 0015 (agrupar por série ou ocultar as reservas do organizador). *Nota (2026-12-10): resolvido pela 0013, P-6 (ADR 0016): as reservas do organizador nas próprias ocorrências são ocultas de `/me/reservations` e `isOrganizer` é sempre `false`; o selo de N4 deixou de aparecer.*
- **N6:** testes de passado via `ExecuteUpdateAsync` em `StartsAt` (padrão `MatchEditCancelTests.cs`), sem `FakeTimeProvider`.
- **N7 (front):** cada subseção com fetch próprio, skeleton, vazio, erro com retry e "Carregar mais" sem duplicar por `reservationId`/`occurrenceId`; aba Organizadas carregada só quando ativada; `role="tablist"/"tab"/"tabpanel"`, `aria-selected`, setas do teclado; aba na URL (`?aba=organizadas`); badges textuais (`Expired` → "Pedido sem resposta", `MatchCancelled` → "Partida cancelada").
- **N8:** "lista de participantes confirmados" por partida: premissa vetável (card mostra contagem; lista completa fica no painel da 0011), citada na PR.
- **N9/N10:** DI em `AddMatchesModule`/`AddReservationsModule`; `ListMyReservationsUseCase` não usa `Set<MatchOccurrence>()`; `/me/matches` usa o índice `Matches.OrganizerId`; `past` = `m.Status = Cancelled OR o.Status = Cancelled OR o.StartsAt <= now`, desempate por `OccurrenceId`.

## Desvios registrados (2026-12-10)

- **CORS parametrizado (fatia 3):** `src/Api/Program.cs` passou a usar `FRONTEND_URL` (padrão `http://localhost:3000`) na política de CORS de desenvolvimento, necessário para o E2E rodar em `E2E_WEB_PORT` diferente de 3000 (I10). Uma linha, comportamento padrão inalterado.
- **Teste do I8:** ficou em `web/tests/match-details-pedidos-hash.test.tsx` (não em `match-details.test.tsx`).
- **Revisão final do Advisor (APROVADO COM AJUSTES, aplicados):** A1 `/minhas-partidas` em `web/proxy.ts`; A2 fronteira `StartsAt == now` testada com relógio fixo (`MatchTestFactory` aceita `TimeProvider`), A3/A4 espera de seção pronta e da resposta de cancelamento no E2E, A7/O3/O7 testes de isolamento e asserções corrigidos; A5 "Tentar de novo" no DESIGN_SYSTEM; A6 TESTING/SECURITY/ADR 0015 descrevem fielmente fixtures e isolamento; O1 `FRONTEND_URL` normalizado (`TrimEnd('/')`, `*` ignorado); O2 join com `MatchLocation` antes de ordenar/paginar; O6–O9 sem ação de código (registrados); O5 redirect de login preserva `?aba=organizadas`; O4/N8 seguem para a descrição do PR.
