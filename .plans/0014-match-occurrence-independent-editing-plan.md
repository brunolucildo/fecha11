# Plano — Match Occurrence Independent Editing

- **Status:** concluído — mesclado na `main` (PR #22); histórico anterior: em implementação (código e testes concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados; PR a abrir) (B1 resolvida pelo responsável; Advisor: ajustes incorporados em "Revisão do Advisor", que prevalece sobre o texto acima quando divergir)
- **Slug:** match-occurrence-independent-editing
- **Spec:** `.specs/0014-match-occurrence-independent-editing.md`
- **Data:** 2026-12-11
- **Branch:** `feat/0014-match-occurrence-independent-editing`, criada de `main` em `4b5b731` (0013 já mesclada, PR #21). PR com base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como nas specs 0010–0013.

## Contexto

Estado após a 0013 (levantamento do código, 2026-12-11):

- **Onde moram os dados:** por ocorrência só `StartsAt`, `EndsAt`, `TotalCapacity`, `MinimumPlayers`, `ConfirmedCount`, `Status`. Nome, descrição, categoria, nível, faixa etária, preço/`IsFree`, `ApprovalMode`, instruções e **todo o endereço** moram no `Match`/`MatchLocation` e são **compartilhados pela série** (ADR 0010 adiou "override por ocorrência").
- **Hoje:** `PATCH /matches/{id}` (substitui a partida inteira, só partida de 1 ocorrência) e `POST /matches/{id}/cancel` respondem `409 series-not-supported` em série (guarda `MatchSeriesGuard`, 0013). Não existe UI de edição/cancelamento no `web`. Cancelar hoje marca `Match` e a ocorrência como `Cancelled` e **não toca nas reservas** (a leitura classifica como `MatchCancelled`, ADR 0014 P-B). `UpdateMatchUseCase` aplica 0006 R8/0010 R13 sob `LockOccurrenceAsync`: com terceiro confirmado só `description`, `additionalInstructions` e `totalCapacity` (≥ `ConfirmedCount`) mudam.
- **Invariante crítico (ADR 0014 item 2):** toda transação que escreve reserva/contador ou toca dado que entra na decisão (status, `StartsAt`, `TotalCapacity`, `MinAge/MaxAge`, `ApprovalMode`) trava a(s) ocorrência(s) primeiro (`FOR NO KEY UPDATE OF o`). Não existe lock em lote.
- **Leitura que já funciona com ocorrência `Cancelled` e `Match` `Active`:** `TryConsumeAsync`/`IsOpen`, listagem/descoberta, `/me/matches`, `/me/reservations` (`MatchCancelled`). Esta spec é o primeiro **produtor** desse estado.

## Objetivo

Editar e cancelar **uma ocorrência** ou **a série**, sem vazamento entre ocorrências, respeitando 0006 R8 por ocorrência, mantendo o invariante de capacidade e sem migration.

## Não-objetivos

Criar série (0013); adicionar ocorrências a série existente; notificar afetados (0018/0019); persistir a lista de "ficaram de fora" (resposta na hora, premissa da spec); rejeitar/cancelar reservas ao cancelar ocorrência (mantém ADR 0014 P-B); override por ocorrência de preço/aprovação/local (exigiria schema novo).

## Usuários e permissões

Só o organizador (`OrganizerId` do claim, nunca do body). `401` sem token, `403 email-not-verified`, `403 not-organizer`, `404 match-not-found` para partida/ocorrência inexistente ou de outra partida.

## Requisitos e regras desta implementação

**Endpoints** (todos `[Authorize(Policy=EmailVerified)]`, rate limit `MatchMutations` nos que podem geocodificar):

| Rota | Efeito |
|---|---|
| `PATCH /api/v1/matches/{id}/occurrences/{occId}` | edita **só campos de ocorrência**: `startsAt`, `endsAt`, `totalCapacity`, `minimumPlayers` (todos obrigatórios, substitui os 4) |
| `POST /api/v1/matches/{id}/occurrences/{occId}/cancel` | cancela uma ocorrência |
| `PATCH /api/v1/matches/{id}/series` | edita campos do `Match` (compartilhados) e propaga campos de ocorrência às elegíveis |
| `POST /api/v1/matches/{id}/series/cancel` | cancela todas as ocorrências futuras |

`PATCH /matches/{id}` e `POST /matches/{id}/cancel` continuam para partida de **uma** ocorrência (comportamento atual idêntico); em partida com mais de uma ocorrência passam a responder `409` problem type `series-scope-required` ("Escolha editar/cancelar uma data ou a série inteira"), mantendo a guarda antes de validação/geocoder. O type `series-not-supported` da 0013 é substituído (mudança de nome documentada).

**Ocorrência (R1, R5, R4):**
- Edição: ordem 404 match → 404 occ (de outra partida) → 403 → transação → **lock da ocorrência primeiro** → revalidação sob lock. Regras 0006 R8 por ocorrência: `Match`/ocorrência cancelada → 409; já iniciada (`StartsAt <= now`) → 409 `occurrence-already-started`; `totalCapacity < ConfirmedCount` → 409 `capacity-below-confirmed`; com terceiro confirmado (`HasConfirmedOtherThanAsync`) só `totalCapacity` muda (`startsAt`/`endsAt`/`minimumPlayers` alterados → 409 `match-frozen`); validações de `MatchFieldValidation` equivalentes (datas futuras, `endsAt > startsAt`, capacidade 1..1000, mínimo ≤ capacidade, ano guard). Nenhuma outra ocorrência é tocada.
- Cancelamento: `Occurrence.Status = Cancelled` sob lock; idempotente; **permitido também depois do início** (como hoje; premissa P-4). `Match.Status` vira `Cancelled` somente quando, depois da operação, **todas** as ocorrências do `Match` estão `Cancelled` (partida de 1 ocorrência: igual a hoje, `Match` e ocorrência canceladas; série com datas já realizadas: `Match` permanece `Active`, detalhes das datas passadas continuam acessíveis).

**Série (R2, R3, R4, R6):**
- Corpo do PATCH da série: campos do `Match` (os mesmos de `MatchFieldsRequest` exceto `startsAt`/`endsAt`: nome, descrição, categoria, nível, idades, `isFree`/preço, `approvalMode`, instruções, endereço) **mais** campos de ocorrência opcionais: `startTime` (`HH:mm`, horário local America/Sao_Paulo), `durationMinutes`, `totalCapacity`, `minimumPlayers`. `startTime`+`durationMinutes` mantêm a data de cada ocorrência e trocam hora/duração (sem deriva; fuso fixo −03:00).
- Elegibilidade por ocorrência (sob lock de **todas**, ordem total por `Id`, antes de qualquer leitura rastreada): ocorrências com `StartsAt <= now` ou `Cancelled` **nunca** mudam (R4) e não são listadas como "ficou de fora por restrição".
- Campos do `Match` são compartilhados: se algum campo **congelado** do `Match` (nome, categoria, nível, idades, preço/`IsFree`, `approvalMode`, endereço) muda e existe ao menos uma ocorrência futura ativa com terceiro confirmado → `409 match-frozen` para a operação inteira, nada é aplicado, e a resposta lista as ocorrências que bloqueiam (P-1). `description` e `additionalInstructions` sempre aplicam.
- Campos de ocorrência (`startTime`/`durationMinutes`/`minimumPlayers`): aplicam só às elegíveis **sem** terceiro confirmado; as com terceiro ficam de fora (R3) e listadas com o motivo. `totalCapacity`: aplica a toda futura ativa se `≥ ConfirmedCount` daquela ocorrência, senão a ocorrência fica de fora (`capacity-below-confirmed`) (R3).
- Resposta `200`: `{ match, applied: [{occurrenceId, startsAt}], skipped: [{occurrenceId, startsAt, reason}] }` (`reason`: `HasConfirmedParticipants`, `CapacityBelowConfirmed`); atomicidade: uma transação, sucesso parcial só no sentido de R3 (nenhum meio-estado). Geocoding fora da transação e do lock, no máximo 1 chamada, só se o endereço mudou. (Nota O10: `applied/skipped` e "OccurrenceSeatGate (lock em lote)" deste texto foram substituídos pela seção "Revisão do Advisor": `results` por campo e `MatchOccurrenceLocking`.)
- Cancelamento da série: cancela todas as ocorrências `Active` com `StartsAt > now` sob lock de todas; passadas não mudam; `Match.Status = Cancelled` só se todas as ocorrências ficarem `Cancelled`. Resposta `{ matchStatus, cancelled: [{occurrenceId, startsAt}] }`; idempotente.
- Lock em lote: nova operação interna em Matches (`LockMatchOccurrencesAsync(matchId)`: `SELECT ... FROM MatchOccurrences WHERE MatchId=@m ORDER BY Id FOR NO KEY UPDATE`) na transação, como **primeiro** passo; caminhos de reserva continuam travando 1 ocorrência (sem ciclo de espera). Teto de 52 ocorrências.

**Front** (não existe UI de edição hoje): barra de ações do organizador na tela de detalhes (`match.isOrganizer`): "Editar" e "Cancelar" com escolha **"Só esta data" / "Toda a série"** e resumo de quantas ocorrências seriam afetadas; página `/matches/{id}/editar` (aba "Esta data": data/hora, capacidade, mínimo; aba "Toda a série": campos do `Match` + horário/duração/capacidade/mínimo); partida de 1 ocorrência mostra a mesma tela com rótulos simples. Resultado de edição de série mostra "N datas atualizadas; M ficaram de fora" com a lista e o motivo. Cancelamento com confirmação. Estados carregando/erro. `MatchDetails` passa a expor `occurrenceStatus` da ocorrência corrente para desabilitar "Quero jogar" em ocorrência cancelada.

## Contratos de dados

Sem migration, sem coluna nova. Novos: `IOccurrenceSeatGate` inalterado (contrato em Shared); lock em lote é interno de Matches. Novos outcomes/problem types: `series-scope-required` (409, substitui `series-not-supported`), reaproveita `occurrence-already-started`, `capacity-below-confirmed`, `match-frozen`, `match-cancelled`, `not-organizer`, `match-not-found`.

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Sem override por ocorrência: editar uma data isolada só muda `startsAt/endsAt/totalCapacity/minimumPlayers`; preço/aprovação/local/nome/idade só via "toda a série" | decidido (evita schema) | Override por ocorrência exigiria migration (colunas/tabela) → seria pendência bloqueante; adiado como no ADR 0010 |
| P-1: campo **congelado do `Match`** alterado na série com terceiro confirmado em alguma futura ativa → `409 match-frozen` da operação inteira (nada aplicado), listando bloqueadoras | premissa não confirmada, vetável | R3 da spec fala em ocorrências "ficarem de fora", mas esses campos são compartilhados e não podem aplicar só a algumas; alternativa seria aplicar e afetar ocorrências com confirmados (contradiz R3) |
| P-2: campos de ocorrência na série (hora, duração, mínimo): aplica às elegíveis sem terceiro; as demais ficam de fora com motivo (R3) | premissa não confirmada, vetável | |
| P-3: edição de série muda hora/duração por `startTime`+`durationMinutes` mantendo a data de cada ocorrência (não existe "mover datas") | premissa não confirmada, vetável | |
| P-4: cancelar uma ocorrência isolada é permitido mesmo depois do início (como hoje); série e edições nunca tocam passadas (R4) | premissa não confirmada, vetável | |
| P-5: `Match.Status = Cancelled` só quando todas as ocorrências ficam `Cancelled`; série com datas realizadas segue `Active` | premissa não confirmada, vetável | Evita 410 em datas já realizadas e preserva `History` das reservas |
| P-6: cancelar ocorrência/série não rejeita nem altera reservas (ADR 0014 P-B); leitura classifica `MatchCancelled` | premissa não confirmada, vetável | Mantém o comportamento atual |
| P-7: `PATCH/cancel /matches/{id}` em série → 409 `series-scope-required` | premissa não confirmada, vetável | Alternativa: interpretar como "série"; ambíguo, preferi contrato explícito |
| P-8: "ficaram de fora" só na resposta, sem persistência (premissa da spec) | premissa da spec | |
| Concorrência | decidido | Lock-first em lote por `Id` (ordem total); caminhos de reserva travam 1 ocorrência; testes com lock externo |

## Abordagem

1. Lock em lote + rotas de ocorrência (editar/cancelar), troca da guarda para `series-scope-required`, regra de `Match.Status`.
2. Rotas de série (editar/cancelar) com elegibilidade, `409 match-frozen`, resultado `applied/skipped`, atomicidade e lock em lote; testes de concorrência com lock externo.
3. Front: barra de ações, página de edição, cancelamento, resultado parcial, `occurrenceStatus` em detalhes.
4. Docs, ADR 0017, mapa P1, revisão final do Advisor.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: editar/cancelar uma ocorrência + lock em lote + `series-scope-required` | R1, R5, R7 | Integração: só a ocorrência alvo muda (série de 4 editando a 2ª, comparação de todas as irmãs), regras 0006 R8 por ocorrência (iniciada, capacidade < confirmados, congelada com terceiro), 403/404 (ocorrência de outra partida), cancelamento isolado mantém as demais ativas e `Match` `Active`, última ocorrência cancelada → `Match` `Cancelled`, partida única inalterada (regressão), reservas intactas após cancelar, concorrência com lock externo (reservar × editar/cancelar a mesma ocorrência) | concluída — 684 testes (53 novos: 27 + 4 concorrência + reescritas da guarda), format só 5 WHITESPACE pré-existentes, banco vazio; teste flaky pré-existente da 0008 corrigido (empate por StartsAt, só teste) |
| 2 | Back: editar/cancelar a série | R2, R3, R4, R6 | Integração: série sem terceiros muda tudo, série mista (3ª com terceiro + capacidade abaixo → ela fica de fora e é listada), passadas nunca mudam, `match-frozen` atômico (nada aplicado), geocoder 1 vez/0 vezes, cancelamento de série só futuras, `Match.Status` conforme P-5, idempotência, 403/404, "vazamento zero" explícito, concorrência: dois PATCH de série simultâneos (sem deadlock, resultado consistente) e reservar × cancelar série com lock externo | concluída — 737 testes verdes em 2 execuções seguidas (53 novos: 48 + 5 concorrência), format só 5 WHITESPACE pré-existentes, banco vazio; extra: skip `MinimumAboveCapacity`; reenvio com terceiro lista `HasConfirmedParticipants` onde o valor ainda difere |
| 3a | Front: extrair os campos do formulário de criação para componente compartilhado (sem mudar comportamento) | — | Regressão: `criar-partida*.test.tsx` e `match-creation.spec.ts` | concluída — Vitest 559 verdes (38 arquivos; 5 execuções seguidas sem falha), lint+tsc+build ok; E2E 15 arquivos passando um a um (61 testes, inclui `match-occurrence-edit` 6/6); back 746 verdes (2 execuções), format só 5 WHITESPACE pré-existentes; Postgres temporário 5440 |
| 3b | Front: barra de ações do organizador, cancelar data/série com confirmação (resumo por `dryRun`), `isClosed` também para ocorrência cancelada (A10) | UI §7.4 | Vitest + E2E (cancelar uma data: as outras seguem; cancelar a série) | concluída — Vitest 559 verdes (38 arquivos; 5 execuções seguidas sem falha), lint+tsc+build ok; E2E 15 arquivos passando um a um (61 testes, inclui `match-occurrence-edit` 6/6); back 746 verdes (2 execuções), format só 5 WHITESPACE pré-existentes; Postgres temporário 5440 |
| 3c | Front: página `/matches/{id}/editar`, aba "Esta data" | R1 (UI) | Vitest + E2E (editar só a 2ª data) | concluída — Vitest 559 verdes (38 arquivos; 5 execuções seguidas sem falha), lint+tsc+build ok; E2E 15 arquivos passando um a um (61 testes, inclui `match-occurrence-edit` 6/6); back 746 verdes (2 execuções), format só 5 WHITESPACE pré-existentes; Postgres temporário 5440 |
| 3d | Front: aba "Toda a série", resumo prévio (`dryRun`), aviso de campos travados e resultado parcial | R2, R3 (UI) | Vitest + E2E (editar série toda; série mista mostra "M ficaram de fora") | concluída — Vitest 559 verdes (38 arquivos; 5 execuções seguidas sem falha), lint+tsc+build ok; E2E 15 arquivos passando um a um (61 testes, inclui `match-occurrence-edit` 6/6); back 746 verdes (2 execuções), format só 5 WHITESPACE pré-existentes; Postgres temporário 5440 |
| 4 | Docs + ADR 0017 + mapa P1 + revisão do Advisor | — | revisão final do Advisor; gates completos | concluída (documentação, 2026-12-11): `.adrs/0017-edicao-cancelamento-ocorrencia-e-serie.md` (`proposto`), `.adrs/README.md`, nota de P-5 resolvida em `.adrs/0016-*`, `.docs/{API,DATA,ARCHITECTURE,SECURITY,QA,TESTING,DESIGN_SYSTEM}.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0014-*` (status e refinamento), nota de substituição de `series-not-supported` em `.plans/0013-*` e `.specs/0013-*`; **revisão final: APROVADO COM AJUSTES, aplicados**; gates completos e PR pendentes |

## Arquivos previstos

`src/Modules/Matches/Application/{OccurrenceSeatGate (lock em lote), UpdateOccurrenceUseCase, CancelOccurrenceUseCase, UpdateSeriesUseCase, CancelSeriesUseCase, MatchSeriesGuard, UpdateMatchUseCase, CancelMatchUseCase, GetMatchDetailsUseCase}.cs`, `Presentation/Controllers/MatchesController.cs` (ou controller de ocorrências/série), DI; testes em `src/Tests/Fecha11.Api.Tests/Matches/` (reescrever os 5 testes da guarda 409 em `MatchSeriesTests.cs`) e `Reservations/` (concorrência); `web/app/matches/[id]/*`, `web/app/matches/[id]/editar/*`, `web/lib/*`, `web/tests`, `web/e2e`; `.docs/{API,DATA,ARCHITECTURE,SECURITY,QA,TESTING,DESIGN_SYSTEM}.md`, `.adrs/0017-*.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0014-*.md`.

## Testes

Integração com Postgres real em banco vazio dedicado (`fecha11_test0008`, nunca `fecha11_dev`; 5432 ocupada por container alheio → Postgres temporário em outra porta + `ConnectionStrings__Fecha11Db` e `FECHA11_TEST_DB_CONNECTION`); concorrência com lock externo (modelo `ReviewVsMatchChangesConcurrencyTests`); Vitest; Playwright por arquivo (flake de `confirmar-email` documentado).

## Riscos e rollback

- É a operação mais sensível ao invariante de capacidade: lock em lote com ordem total e teste de concorrência; nenhum caminho altera `ConfirmedCount` (só o gate).
- Propagação vazando entre ocorrências: teste dedicado de série mista com comparação de **todas** as colunas das irmãs.
- Rollback = reverter o commit (sem migration); ocorrências já canceladas/editadas permanecem válidas.
- Dívida: sem override por ocorrência (decisão registrada), sem notificação (0018), sem persistir "ficou de fora".

## Critério de pronto

Acceptance Criteria da spec §6 atendidos e testados; regressões verdes (listagem, detalhes, edição/cancelamento de partida única, reservas, `/me/*`); ADR 0017 `proposto`; docs atualizados; revisão final do Advisor; PR aberto (sem merge).

## Perguntas abertas

Nenhuma bloqueante (RULES §8) **desde que** se mantenha "sem override por ocorrência"; P-1 a P-8 só alteram comportamento reversível por código. A validar pelo Advisor: se a interpretação de R3 (P-1) é pendência bloqueante.

## Pendência bloqueante registrada (2026-12-11) — Advisor: REPROVADO até resposta

**B1 (RULES §8):** R3/§5 da spec pedem sucesso parcial por ocorrência, inclusive em "localização", mas preço, aprovação, idade, nome, categoria, nível e endereço moram no `Match` e valem para toda a série. Aplicar só em algumas datas exige override por ocorrência (migration). Opções: (A) recusar a edição de série inteira com 409 listando as datas bloqueadoras (descrição/instruções livres) — recomendada pelo Advisor; (B) sucesso parcial por campo (campos compartilhados congelados não mudam para nenhuma data); (C) override por ocorrência com migration (ADR + escopo maior); (D) dividir a série (não recomendada). Complementar: "editar só esta data" muda apenas início/fim/capacidade/mínimo, e campos compartilhados alterados na série aparecem também nas datas passadas.

Ajustes A1–A12 e observações O1–O9 do Advisor serão incorporados após a resposta do responsável. Todo o desenvolvimento está parado até lá; plano em `rascunho`.

## Resposta do responsável à B1 (2026-12-11)

- **Opção A escolhida:** na edição de série, campo **congelado do `Match`** alterado com terceiro confirmado em alguma data futura ativa → `409 match-frozen` da operação inteira (nada aplicado), listando as datas que bloqueiam; `description` e `additionalInstructions` sempre livres. Sem migration; override por ocorrência fica como dívida/spec futura.
- **Limites aceitos:** editar "só esta data" muda apenas `startsAt`/`endsAt`/`totalCapacity`/`minimumPlayers`; campos compartilhados alterados na série aparecem também nas datas já realizadas.
- P-1 passa de premissa a **decisão do responsável**; o desvio em relação ao texto literal de R3 fica registrado no ADR 0017 e na PR.

## Revisão do Advisor (2026-12-11) — incorporada (prevalece sobre o texto acima)

- **A1 — corrida "última data cancelada":** toda operação que pode escrever no `Match` (`CancelOccurrence`, `CancelSeries`, `UpdateSeries`) usa `LockMatchOccurrencesAsync` (trava **todas** as ocorrências, inclusive passadas/canceladas). `UpdateOccurrence` não escreve no `Match` e trava só a ocorrência alvo. Teste: cancelar em paralelo as duas últimas datas ativas → `Match` termina `Cancelled`.
- **A2 — regras do lock em lote (registrar no ADR 0017):** um único método; `SELECT ... WHERE MatchId=@m ORDER BY "Id" FOR NO KEY UPDATE` sem JOIN; o `UPDATE "Matches"` só depois de todos os locks de ocorrência; nenhum caminho de uma trava só trava uma segunda ocorrência. Testes: dois PATCH de série em paralelo com reservas em ocorrências diferentes; cancelar série × aprovar (Review) na mesma ocorrência (lock externo).
- **A3 — endereço × coordenadas:** sob o lock, se o endereço difere do persistido e não há coordenadas novas (geocodificadas fora do lock para o mesmo par), rollback e `409 concurrent-modification`; endereço e coordenadas sempre gravados como par da mesma requisição (série; no PATCH de partida única, se simples).
- **A4 — resultado por campo:** `results: [{ occurrenceId, startsAt, appliedFields: [...], skipped: [{ fields: [...], reason }] }]`; só reporta "ficou de fora" quando o valor **mudaria** naquela ocorrência (mesma normalização de `ChangesFrozenFields`; reenviar o mesmo corpo não gera skips). Substitui `applied/skipped` do texto acima.
- **A5 — horário na série:** `startTime`/`durationMinutes` juntos ou nenhum; `HH:mm` cultura invariante; `durationMinutes` 1..1440; `totalCapacity` 1..1000; `minimumPlayers <= totalCapacity` efetiva por ocorrência; se a nova hora levar `StartsAt <= now` → skip `WouldStartInPast`; `now` capturado **uma vez depois do lock**; data local = `StartsAt.ToOffset(-03:00).Date` + `startTime`. Guarda de ano (9990) também no PATCH de ocorrência/série; 400 antes do geocoder e do lock.
- **A6 — contrato:** (1) corpo da série = substituição completa dos campos do `Match` (required) + campos de ocorrência opcionais; (2) `/series` em partida de 1 ocorrência e `/occurrences/{occId}` em partida única **aceitos** (série de 1 = partida única); o front usa sempre as rotas novas; (3) série sem nenhuma futura ativa → `409 no-future-occurrences`; (4) editar ocorrência cancelada → novo `409 occurrence-cancelled`; `match-frozen` da série leva extensão `blockingOccurrences: [{ occurrenceId, startsAt }]` (documentar no `API.md`).
- **A7:** novo método no contrato em `/Shared` (ADR 0003): `GetOccurrencesWithConfirmedOtherThanAsync(IReadOnlyCollection<Guid> ids, Guid userId)` em Reservations (uma consulta), chamado depois do lock.
- **A8:** carregar `Match`, `Location` e ocorrências com rastreamento só depois do lock, um único `SaveChanges`; sem misturar `ExecuteUpdate` com entidades rastreadas; nenhum caminho mexe em `ConfirmedCount`; capacidade checada contra `ConfirmedCount` sob lock (CHECK como última barreira).
- **A9 — resumo "quantas datas":** `?dryRun=true` em `PATCH /series` e `POST /series/cancel`: mesma lógica, rollback, resposta com o mesmo formato (sem persistir; sem geocoder real — usa só a pré-checagem; o geocoder só roda no envio real). A UI usa para o resumo e para avisar antes que campos compartilhados estão travados.
- **A10:** front `isClosed = horário passou || ocorrência cancelada` (texto "Data cancelada"), aplicado a `reserveLabel`, `canCancel` e ao `closed` do painel do organizador; o status vem de `match.occurrences[].status`.
- **A11:** fatiamento do front em 3a–3d (tabela acima).
- **A12 — "vazamento zero":** comparar também `MatchLocation` (com coordenadas) e todas as linhas de `MatchReservations`/`ConfirmedCount` antes/depois; leituras `/me/reservations` (`MatchCancelled`), `/me/matches`, listagem sem a data cancelada, detalhes `200` na data cancelada de série ativa e `410` com `Match` cancelado.
- **O1:** guarda `series-scope-required` antes de validação/geocoder; reescrever os 5 testes de `MatchSeriesTests.cs` (corpo inválido → 409, geocoder não chamado); registrar a troca de `series-not-supported` em `API.md` (l.70, 71, 73, 248) e na nota do ADR 0016 P-5. **O2:** `MatchMutations` nos dois PATCH; cancelamentos sem rate limit. **O3:** preview de data cancelada de série ativa: 404 idêntico (como `Match` cancelado). **O4:** `OccurrenceSelection.Choose` cai na última não cancelada quando as futuras estão canceladas. **O5:** edição de data isolada sem checagem contra irmãs (registrar). **O7:** `MatchSeriesGuard` continua seguro (conjunto de ocorrências imutável; repetir no ADR 0017). **O8:** pré-checagem sem lock de `match-frozen` antes do geocoder (sempre revalidada sob lock).
