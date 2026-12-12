# Plano — Estatísticas de jogador

- **Status:** concluído (fatias 1–3; ADR 0026 `proposto` aguarda aceite; PR a pedido de Bruno); Bruno aprovou em 2026-12-12 e autorizou seguir sem pausas; sequência ignora data cancelada e cada encontro conta (confirmados)
- **Slug:** player-statistics
- **Spec:** `.specs/0022-player-statistics.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0022-player-statistics` (a partir da `main` em `a7085bc`; independe da PR #32/0021)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante continua parando tudo.

## Contexto

- Só há um dado real: o histórico de reservas (`MatchReservation`, módulo Reservations). Partida/ocorrência (categoria, nível, organizador, `EndsAt`, status) vivem em Matches e chegam por contrato (`IOccurrenceSummaryLookup`, ADR 0003/0008); módulos só referenciam `Shared`.
- Uma **série** é uma `Match` com várias `MatchOccurrence`; a partida única é uma série de uma ocorrência.
- O organizador recebe uma reserva `Confirmed` na própria partida (`0010` R12), por isso a partida que ele organiza conta em "jogadas" e em "organizadas".
- Não há perfil público de usuário no produto; a spec pede `GET /api/v1/users/{id}/statistics`.

## Decisões de Bruno (quiz de 2026-12-12)

- **Visibilidade:** qualquer usuário autenticado e verificado lê as estatísticas de qualquer outro por id (`GET /api/v1/users/{id}/statistics`), só contagens agregadas. A UI desta spec mostra apenas as próprias, em `/perfil` (sem página de terceiros: não há perfil público).
- **Sequência (R4):** maior número de ocorrências **consecutivas da mesma série** em que o usuário teve reserva `Confirmed`, sem pular nenhuma.
- **Definições:** *jogada* = reserva `Confirmed` + ocorrência já encerrada (`EndsAt <= agora`) + ocorrência e partida não canceladas; quem faltou também conta (não há controle de presença). *Organizada* = partida com ao menos uma ocorrência jogada por esse critério em que o usuário é o organizador. Organizador **conta** nas duas.

## Requisitos e critérios

R1–R6 da spec, com as definições acima. Resposta (todos inteiros ≥ 0; listas vazias, nunca erro, no usuário sem histórico — R6):
`{ totalPlayed, byCategory: [{ id, count }], byLevel: [{ id, count }], organized, longestStreak }`, listas ordenadas por `count` desc e `id` asc.

## Decisões técnicas e premissas

- **D1 — Onde mora:** módulo `Reservations` (`PlayerStatisticsUseCase`), que já consome `IOccurrenceSummaryLookup`. Sem tabela nova, sem migration, sem job: tudo derivado na leitura (a spec deixa "consulta ou view" como decisão de implementação; consulta direta é o menor passo e a escala do MVP é pequena).
- **D2 — Contratos em `Shared/Contracts/Matches`:** `OccurrenceSummary` ganha `CompetitionLevelId` (último parâmetro posicional, como foi feito com `EndsAt`) e um novo `IMatchSeriesLookup.GetEndedOccurrencesAsync(matchIds, now)` → por partida, os ids das ocorrências encerradas e não canceladas em ordem de `StartsAt` (base da sequência). Implementados em Matches.
- **D3 — Cálculo:** (1) reservas `Confirmed` do usuário (um `SELECT` só do `OccurrenceId`); (2) `IOccurrenceSummaryLookup` em lote; (3) filtra encerradas e não canceladas (partida e ocorrência) → *jogadas*; (4) agrupa por categoria/nível em memória; (5) *organizadas* = partidas distintas com `OrganizerId == userId` entre as jogadas; (6) sequência por partida pela lista de `IMatchSeriesLookup` (maior corrida de ids presentes no conjunto de jogadas). Ocorrência cancelada **não quebra** a sequência (ninguém poderia ir) — **premissa não confirmada**.
- **D4 — Acesso e privacidade:** `[Authorize(Policy = EmailVerified)]`; usuário inexistente → `404` (resolvido por `IUserDisplayNameLookup`, sem módulo Users); a resposta nunca traz ids de partida/ocorrência/participantes nem nomes. Política de rate limit própria `PlayerStatistics` por usuário autenticado (consulta por id aberta a qualquer verificado, e custa uma agregação), padrão 30/min.
- **D5 — Front:** `lib/statistics.ts` + `components/player-statistics.tsx` em `/perfil` com carregando/erro (tentar de novo)/vazio ("Jogue sua primeira partida" com link para `/explorar`)/números. Rewrite novo `/api/v1/users/:path*` em `next.config.ts`.
- **D6 — ADR 0026:** estatísticas derivadas sem persistência e visibilidade aberta a qualquer verificado (decisão de privacidade).
- **P1 (premissa, não confirmada):** reserva removida/cancelada depois do jogo não conta (o histórico guarda só o status atual).
- **P2 (premissa):** partida cancelada inteira nunca conta (já coberto por "partida não cancelada").

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: contratos (`CompetitionLevelId`, `IMatchSeriesLookup`), `PlayerStatisticsUseCase`, `GET /api/v1/users/{id}/statistics`, rate limit, ADR 0026 | R1–R6 | Integração Postgres real com histórico conhecido: total, categoria, nível, organizadas, sequência (série com buraco, série com data cancelada, duas séries), cancelada passada não conta, reserva Pending/Waitlisted/Cancelled não conta, ainda não encerrada não conta, usuário sem histórico → zeros, outro usuário só agregados (JSON sem ids/nomes), 404 inexistente, 401, 403 e-mail não verificado, 429 | **concluída** — contratos `IPlayerStatisticsSource` e `IUserExistenceLookup` (sem mexer em `OccurrenceSummary`, A1), `PlayerStatisticsUseCase`, endpoint, rate limit `PlayerStatistics`, ADR 0026 `proposto`; `PlayerStatisticsTests` 16/16; grupos Reservations+Matches+Identity+Statistics 842/842; `dotnet format` ok |
| 2 | Front: `lib/statistics.ts`, `PlayerStatistics` em `/perfil`, rewrite `/api/v1/users` | R1–R3, R6 | Vitest: números, vazio, carregando, erro com retry, 401 | **concluída** — `lib/statistics.ts`, `PlayerStatistics` em `/perfil`, rewrite `/api/v1/users/:path*`; Vitest 794/794 (6 novos); lint, tsc e build ok |
| 3 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + gates finais | todos | E2E: usuário vê zeros; joga uma partida (dev `move-to-past` não existe nesta branch — ver risco) e o contador sobe | **concluída** — E2E `player-statistics.spec.ts` 4/4; regressão de perfil e recuperação de senha verde (o primeiro teste de `profile-preferences` falhou duas vezes ao rodar logo após partida a frio do servidor e passou isolado, 3/3); endpoint dev `move-to-past` copiado byte a byte da 0021 (A9) com teste (404 em Production); docs atualizadas |

## Testes

Integração com Postgres real, relógio via `TimeProvider`; ocorrências passadas por fixture (`InsertOccurrenceAsync` com `startsAt` no passado). Vitest dos estados da UI. E2E Playwright dos fluxos da spec.

## Riscos e rollback

- **E2E sem partida passada:** criar partida passada é impossível pela API e o endpoint dev `move-to-past` está na PR #32 (0021), não nesta branch. Opções: (a) E2E de zeros + bloco de contagem por seed de dev novo nesta spec, (b) criar um endpoint dev próprio desta spec. Recomendado (b), mínimo: `POST /api/v1/dev/occurrences/{id}/move-to-past` só em Development; se a 0021 entrar antes, o conflito de mesclagem é trivial (mesma rota) e resolve-se ficando com uma versão.
- Custo: leitura por usuário é O(reservas confirmadas) com um lote de resumo; revisitar com cache/view se crescer (spec §9).
- Sem migration: rollback = reverter código.
- Enumeração: ids são GUID, 404 para inexistente é a única diferença observável (usuário existe/não existe) — risco aceito, mitigado por rate limit.

## Critério de pronto

Gates de `QA.md` verdes (back, front, E2E); ADR 0026 registrado (`proposto`); docs atualizadas; spec e plano com status final.

## Perguntas abertas

Nenhuma bloqueante. Premissas: sequência ignora data cancelada (D3), P1.

## Revisão do Advisor (prevalece sobre o texto acima)

Veredito: APROVADO COM AJUSTES. Pendência bloqueante curta (duas confirmações de produto, abaixo).

- **A1 — `EndsAt` não existe em `OccurrenceSummary` na `main`** (só na 0021/PR #32). **Não alterar `OccurrenceSummary`:** novo contrato `Shared/Contracts/Matches/IPlayerStatisticsSource` (implementado em Matches) com (a) para ocorrências dadas: `MatchId`, `SportCategoryId`, `CompetitionLevelId`, `OrganizerId`, `EndsAt` e status, já filtrando encerradas e não canceladas; (b) por série, ids das ocorrências encerradas e não canceladas em ordem de `StartsAt`; (c) contagem de partidas organizadas. Substitui D2.
- **A2 — "Organizadas" não sai das jogadas:** o organizador pode cancelar a própria reserva (`ReviewReservationUseCase.cs:98-103`; só o `Remove` é bloqueado, `:112`). Organizadas = contada em Matches (`OrganizerId == userId`, partida não cancelada, ao menos uma ocorrência encerrada e não cancelada). Teste: organizador cancela a própria reserva antes do jogo → conta em organizadas, não em jogadas. Substitui D3(5).
- **A3 — P1 vira fato do código:** `Cancel`/`Remove` são bloqueados depois do início (`ReviewReservationUseCase.cs:160`); reserva `Confirmed` fica congelada após o início.
- **A4 — Cancelar ocorrência já passada é possível** (`CancelOccurrenceUseCase.cs:91-96`, `CancelMatchUseCase.cs:122-128`): o total de todos pode cair depois do jogo. Coerente com R1; registrado no ADR 0026. Teste: ocorrência passada cancelada depois → total cai.
- **A5 — 404 por contrato próprio** `IUserExistenceLookup.ExistsAsync` (não `IUserDisplayNameLookup`, que mistura perfil inexistente e nome vazio). Usuário anonimizado → 404 (obrigação registrada em `SECURITY.md` para a futura anonimização). Usuário existente sem perfil/nome → 200 com zeros.
- **A6 — Unidades:** `totalPlayed`, `byCategory`, `byLevel` contam **ocorrências** (jogos); `organized` conta **partidas**. Texto da UI e da API diz "jogos" e "partidas organizadas" (sujeito à confirmação 2 abaixo).
- **A7 — Segurança:** ADR 0026 registra que hoje nenhuma resposta expõe `userId` de terceiros (`ReservationsController.cs:403`), então a leitura por id só é alcançável com id obtido por fora, e passa a valer de verdade quando algum recurso expuser `userId`; e o risco de inferência (consultar em torno do fim de um jogo revela presença). Rate limit `PlayerStatistics` 30/min, partição por `NameIdentifier` com IP de reserva (`Program.cs:512-517`), `RateLimiting:PlayerStatistics:PermitLimit`; resposta com `Cache-Control: no-store`; teste de que a resposta para outro usuário tem a mesma forma, sem ids nem nomes.
- **A8 — Sequência:** ocorrência encerrada em que o usuário ficou Pending, Rejected, Waitlisted ou Cancelled **quebra** a corrida; ordem pelo `StartsAt` atual (pode ter sido editado, spec 0014). Cobrir com teste.
- **A9 — E2E:** copiar **byte a byte** o endpoint `move-to-past` de `feat/0021-match-organizer-reviews:src/Api/Program.cs` (≈ linha 818) e os testes "só em Development"/404, para a mesclagem não conflitar.
- **A10 — Testes extras na fatia 1:** casos de A2 e A4; série cancelada por `CancelSeries` ainda conta as ocorrências passadas; 404 para id inexistente e 200 com zeros para existente sem perfil; rate limit baixo configurado no teste.

## Resultado final

Backend 1082/1082, `dotnet format` ok; Vitest 794/794, lint, tsc e build ok; E2E `player-statistics.spec.ts` 4/4. Premissas D3 (data cancelada ignorada) e cada encontro = um jogo confirmadas por Bruno em 2026-12-12; P1 virou fato do código (`Cancel`/`Remove` bloqueados após o início).
