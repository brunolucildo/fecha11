# Plano — Manual review, cancellation & removal of reservations

- **Status:** concluído (fatias 1a–4 feitas; revisão final do Advisor: APROVADO COM AJUSTES, ajustes aplicados; PR aberta, merge e aceite do ADR 0014 dependem do Bruno)
- **Slug:** reservation-manual-review-cancellation
- **Spec:** `.specs/0011-reservation-manual-review-cancellation.md`
- **Data:** 2026-12-07
- **Branch:** `feat/0011-reservation-manual-review-cancellation`, criada de `main` em `4cbbbd6` (0010 já mesclada, PR #18). PR com base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como na 0010.

## Contexto

A 0010 entregou o pedido de vaga (automático confirma, manual cria `Pending`), `ConfirmedCount` com `CHECK`, a trava `IOccurrenceSeatGate` (lock `FOR NO KEY UPDATE` + `UPDATE` condicional) e o índice único parcial (`Pending`/`Confirmed`). Faltam as transições do ciclo de vida: aprovar, rejeitar, cancelar (participante) e remover (organizador), mais a lista de solicitações do organizador e as telas.

## Objetivo

Completar o ciclo de vida da reserva reaproveitando literalmente o mecanismo da 0010: toda mudança que consome ou libera vaga acontece sob o lock da ocorrência, na mesma transação, e `ConfirmedCount` continua igual ao número de reservas `Confirmed` (invariante R14 da 0010).

## Não-objetivos

Lista de espera, notificações (P1), "Minhas Partidas" (0012), reabrir reserva cancelada/rejeitada/removida (exige novo pedido, que o índice parcial já permite), edição por ocorrência (0014).

## Usuários e permissões

- Organizador da partida: lista, aprova, rejeita e remove (reserva de **outro** usuário).
- Dono da reserva: cancela a própria reserva (inclusive o organizador, R7).
- Demais usuários autenticados com e-mail verificado: `403`. Reserva ou ocorrência inexistente ou fora da partida da URL: `404` (checado antes da permissão, para não distinguir por existência de outra partida).
- Sem token `401`; e-mail não verificado `403 email-not-verified` (policy `EmailVerified`, igual à 0010).

## Fluxos e estados

Transições (`MatchReservationStatus`): `Pending → Confirmed` (aprovar), `Pending → Rejected`, `Pending|Confirmed → Cancelled` (participante), `Confirmed → Removed` (organizador). Estados finais não voltam. Só `Confirmed` consome vaga.

## Requisitos (da spec) e regras desta implementação

| ID | Regra |
|---|---|
| R1 | `GET /api/v1/matches/{id}/occurrences/{occId}/reservations?status=Pending\|Confirmed` (default `Pending`), só organizador. Item: `{ reservationId, displayName, status, createdAt, isOrganizer }`; ordenado por `createdAt` ascendente, máximo 100 itens. `displayName` via `IUserDisplayNameLookup` (sem perfil: `"Participante"`). Nunca e-mail, telefone, data de nascimento nem `userId`. Lista vazia `200 []`. |
| R2 | Aprovar: sob o lock, relê a reserva; `Pending` e ocorrência aberta; `IOccurrenceSeatGate.TryConsumeAsync`; `Granted` → `Confirmed`. `200 { reservationId, status }`. |
| R3 | `TryConsume` devolve `Full` → rollback e `409 occurrence-full`; sem consumir. |
| R4 | Rejeitar: sob o lock, reserva `Pending` → `Rejected`; não toca o contador. |
| R5 | Aprovar/rejeitar com partida cancelada ou ocorrência iniciada: `409 occurrence-closed` (decide sob o lock). |
| R6 | Cancelar a própria reserva: `Pending` → `Cancelled`; `Confirmed` → `Cancelled` e `IOccurrenceSeatGate.ReleaseAsync` (`UPDATE ... SET ConfirmedCount = ConfirmedCount - 1 WHERE ConfirmedCount > 0`). Repetir cancelamento de reserva já `Cancelled` é idempotente (`200`). |
| R7 | Remover: só reserva `Confirmed` de **outro** usuário (organizador removendo a própria: `409 cannot-remove-organizer`); `Confirmed` → `Removed` + `ReleaseAsync`. Reserva `Pending` na remoção: `409 reservation-not-confirmed` (use rejeitar). |
| R8 | Permissão: não organizador tentando aprovar/rejeitar/remover/listar → `403 not-organizer`; não dono tentando cancelar → `403 not-reservation-owner`. |
| R9 | Concorrência: duas aprovações para a última vaga → exatamente uma `Confirmed`, a outra `409 occurrence-full`; mesma reserva aprovada duas vezes simultâneas → uma `200`, outra `409 reservation-not-pending`; aprovar × cancelar da mesma reserva → desfechos válidos, invariante preservado. |
| R10 | Estado inválido: aprovar/rejeitar reserva não `Pending` → `409 reservation-not-pending`; cancelar reserva `Rejected`/`Removed` → `409 reservation-not-active`; remover não `Confirmed` → `409 reservation-not-confirmed`. |
| R11 | Cancelar e remover só com a ocorrência aberta (partida ativa e ocorrência futura); senão `409 occurrence-closed`, para não reescrever o histórico de uma partida já realizada ou cancelada (premissa P-A abaixo). |
| R12 | Efeito visível: a vaga liberada aparece em `availableSlots` na listagem e nos detalhes imediatamente (a coluna já é a fonte; teste de ponta a ponta). Edição da partida volta a ficar livre quando a última confirmação de outro usuário sai (`HasConfirmedOtherThanAsync`, sem código novo). |

## Contratos de dados

Novos endpoints (controller de Reservations, base `/api/v1/matches/{id}/occurrences/{occId}/reservations`): `GET` lista; `POST /{reservationId}/approve`, `/reject`, `/cancel`, `/remove` → `200 { reservationId, status }`. Erros como ProblemDetails (`https://fecha11.app/errors/<code>`), mesmo padrão da 0010.

Contratos em `/Shared`: `IOccurrenceSeatGate` ganha `ReleaseAsync(occurrenceId, ct)`; `OccurrenceInfo` ganha `OrganizerId` (uso interno entre módulos; nunca serializado). Sem tabela, coluna ou migration nova: `MatchReservation.Status` já tem todos os valores e `UpdatedAt` existe.

## Integrações

Nenhuma externa. `IUserDisplayNameLookup` (Users) para o nome na lista.

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Mesmo lock e mesma ordem de locks da 0010 em todas as transições (lock da ocorrência primeiro, reserva carregada depois, sob o lock) | decidido | Evita deadlock e dispensa trava nova (spec §9) |
| P-A: cancelar/remover só com ocorrência aberta | premissa não confirmada, vetável | Spec só proíbe aprovar/rejeitar fechada (R5); reversível |
| P-B: ao cancelar a partida, as reservas `Pending` ficam como estão (não são rejeitadas em massa) | premissa não confirmada, vetável | Pergunta §11 da spec, marcada como não bloqueante; o default mais conservador; nenhuma tela as mostra. Reversível |
| P-C: lista mostra só nome de exibição | decidido (PII mínima, `SECURITY.md`) | "dados do solicitante" da spec = nome de exibição |
| P-D: sem rate limit nas ações | igual à 0010 (P3) | |
| N+1 de nomes na lista (≤ 100 itens) | aceito | Lookup em lote fica para quando houver necessidade |

## Abordagem

1. `OccurrenceInfo.OrganizerId` + `IOccurrenceSeatGate.ReleaseAsync` (implementação em Matches, `UPDATE` condicional).
2. `ReviewReservationUseCase` (approve/reject/cancel/remove) em Reservations/Application: carga leve sem tracking para 404 e 403 → transação (`BeginTransactionAsync` direto) → `LockOccurrenceAsync` primeiro → recarrega reserva rastreada → valida estado/abertura → aplica transição (+ `TryConsume`/`Release`) → `SaveChanges` → commit. Rollback em todo retorno antecipado. Logs só com ids.
3. `ListReservationsUseCase`: organizador, filtro por status, 100 itens, nome via contrato.
4. Controller: 5 ações, `UserId` sempre do claim.
5. Front (detalhes): painel do organizador (pendentes com aprovar/rejeitar; confirmados com remover; vazio dedicado; loading por ação; erros por código) e botão "Cancelar minha reserva" com confirmação para o participante (inclui organizador sobre a própria reserva).
6. Docs e ADR 0014.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1a | Back: approve/reject + `OrganizerId` em `OccurrenceInfo` + transição condicional sob lock | R2–R5, R8–R10 | Integração (sucesso, estado inválido, 403, 404, 401, `occurrence-closed`, idade revalidada, `Pending` de partida que virou Automatic ainda aprovável); concorrência: 2 aprovações na última vaga (20 repetições), mesma aprovação 2×, aprovar × cancelar; teste determinístico de serialização (conexão externa segura o lock) | concluída — `dotnet test` em banco vazio: 404 aprovados, 0 falhas (+27: integração, concorrência 20 repetições, serialização determinística); `dotnet format`: restam só os 5 WHITESPACE pré-existentes de `Program.cs` (QA.md; os 4 de `RequestReservationConcurrencyTests.cs` vindos da 0010 foram corrigidos); reexecutado de forma independente. Desvios: `age-not-allowed`/`birth-date-required` reaproveitam os textos da 0010 ("Sua idade...") |
| 1b | Back: cancel/remove + `ReleaseAsync` | R6, R7, R9–R11 | Integração (cancelar idempotente, `Rejected`/`Removed` → `reservation-not-active`, remover organizador, remover `Pending`, `occurrence-closed`); dois cancelamentos simultâneos da mesma `Confirmed` = um único decremento; cancelar × novo pedido; `ConfirmedCount = 0` forçado com linha `Confirmed` → 500 e estado intacto; efeitos colaterais (I6) | concluída — `dotnet test` em banco vazio: 453 aprovados, 0 falhas (+49: cancelar/remover, concorrência 20 repetições, serialização determinística, divergência forçada → 500 com estado intacto, efeitos colaterais, P-E); `dotnet format`: só os 5 WHITESPACE pré-existentes de `Program.cs`; reexecutado de forma independente. Não coberto: `availableSlots` na listagem após cancelar/remover (vai na fatia 2), P-B sem teste |
| 1c | Back: detalhes ganham `myReservationId`, `isOrganizer`, `myLastOutcome` | R1, R6 (UI), spec §5 | Integração: valores por papel/estado; JSON bruto sem `userId`; ajuste de `MatchDetailsTests` (conjunto exato de campos) | concluída — `dotnet test` em banco vazio: 465 aprovados, 0 falhas (+12: 10 em `MatchDetailsReservationStateTests`, ajuste de `MatchDetailsTests` por contrato novo); `dotnet format`: só os 5 WHITESPACE pré-existentes; reexecutado de forma independente. `IReservationStatusLookup.GetStatusAsync` foi substituído por `GetMyReservationAsync` (id + status ativo + último desfecho) |
| 2 | Back: lista paginada de solicitações/participantes + `GetDisplayNamesAsync` | R1, R8, R12 | Integração: só organizador, filtro, `status` inválido 400, ordem estável, vazio, paginação, sem PII no JSON bruto, `availableSlots` volta após cancelar/remover | concluída — `dotnet test` em banco vazio: 489 aprovados, 0 falhas (+24: lista, permissões, status, ordem, paginação, sem PII, nomes em lote, `availableSlots` na listagem após cancelar/remover); `dotnet format`: só os 5 WHITESPACE pré-existentes; reexecutado de forma independente. Desvios: paginação `page`/`pageSize` (padrão do projeto, máx. 50) em vez de `offset`/`limit`, sem `totalCount`; `status=` vazio equivale a ausente (Pending) |
| 3 | Front: painel do organizador e cancelamento do participante | R1–R8 (UI) | Vitest (estados, confirmação, erro por código, vazio, loading/erro da lista, anti-duplo-clique, recarga em 409); E2E Playwright **sequencial** (organizador aprova e solicitante vê "Vaga confirmada"; rejeita e solicitante vê o aviso; participante cancela e a vaga reaparece; remover; aprovar com partida cheia mostra `occurrence-full`) | concluída com ressalva — lint, `tsc`, build e Vitest (24 arquivos, 292 testes) reexecutados de forma independente: limpos/aprovados. E2E Playwright NÃO reexecutado por mim: a porta 3000 está ocupada por um processo alheio (`bun`, projeto não relacionado) e o `playwright.config.ts` e os specs fixam `localhost:3000`. O Tester rodou os E2E numa cópia temporária em outra porta (já removida; specs commitados intactos): `reservation-review` 5/5, `reservation-request` 6/6, `match-details` 6/6; suíte completa: 27 passaram, 4 falharam (3 na flake `confirmar-email` "link inválido"; `health.spec` por configuração temporária da porta), 10 não rodaram. Rodada oficial na porta 3000 pendente (liberar a porta). Desvios: rótulo "Cancelar vaga" (microcopy do `BRAND.md`, em vez de "Cancelar minha reserva"); copy do painel é do Dev e não está no `BRAND.md` (conferir); com a ocorrência encerrada o painel lista e esconde os botões |
| 4 | Docs + ADR 0014 + mapa do épico | — | revisão final do Advisor; gates completos | concluída — ADR 0014 `proposto`, docs, spec e mapa do épico atualizados; revisão final do Advisor: APROVADO COM AJUSTES, ajustes aplicados (limite de `page` na lista, 401 e anti-duplo-envio no painel, invariante da trava reescrito, testes determinísticos rejeitar × cancelar partida e aprovar × edição de faixa etária). Gates finais reexecutados por mim: `dotnet build` 0 avisos/0 erros; `dotnet test` em banco vazio 493/493; `dotnet format` só os 5 WHITESPACE pré-existentes; lint e `tsc` limpos; Vitest 296/296; build do front sem erro. E2E na porta 3000 não reexecutado (porta ocupada por processo alheio) |

## Arquivos previstos

`src/Shared/Contracts/Matches/{OccurrenceInfo,IOccurrenceSeatGate}.cs`; `src/Modules/Matches/Application/{OccurrenceInfoProvider,OccurrenceSeatGate}.cs`; `src/Modules/Reservations/Application/{ReviewReservationUseCase,ListReservationsUseCase}.cs`; `.../Presentation/Controllers/ReservationsController.cs`; módulo Reservations referencia o contrato de Users (já usa Shared); testes em `src/Tests/Fecha11.Api.Tests/Reservations/`; `web/app/matches/[id]/*` e componentes novos do painel; `web/tests`, `web/e2e`; `.docs/{API,ARCHITECTURE,DATA,SECURITY,QA,TESTING}.md`, `.adrs/0014-*.md`.

## Testes

Banco de teste: sempre `fecha11_test0008` vazio (`ConnectionStrings__Fecha11Db`), nunca `fecha11_dev`; limpar antes de cada `dotnet test` se um E2E tiver rodado. Fixtures de concorrência inseridas direto no banco. Verificar sempre linhas de `MatchReservations` e `ConfirmedCount`.

## Riscos e rollback

Risco crítico: concorrência na aprovação (mitigado pelo mesmo lock/gate da 0010). Sem migration: rollback é reverter o código. Corrida residual conhecida: sem `lock_timeout` (registrada na 0010).

## Critério de pronto

Critérios de aceite da spec atendidos; gates de `QA.md` verdes (flakes conhecidas registradas, não mascaradas); ADR 0014 `proposto`; PR aberta sem merge.

## Perguntas abertas

Nenhuma bloqueante. P-A e P-B seguem como premissas vetáveis pelo Bruno (registradas na PR).

## Revisão do Advisor (2026-12-07) — APROVADO COM AJUSTES, incorporados

Sem pendência bloqueante (RULES §8): P-A e P-B restringem sem destruir dado e revertem só com código; seguem vetáveis.

**Ajustes de contrato e regras (prevalecem sobre o texto anterior):**

- **B1:** `GET /matches/{id}` ganha `myReservationId: Guid | null` (reserva ativa do usuário; `IReservationStatusLookup` passa a devolver id + status), `isOrganizer: bool` e `myLastOutcome: "Rejected" | "Removed" | null` (última reserva do usuário na ocorrência quando não há ativa e ela terminou em `Rejected`/`Removed`; `Cancelled` fica `null`; o front mostra um aviso, spec §5). `myReservationStatus` não muda. Nada serializa `userId`/`OrganizerId`. Arquivos adicionais: `GetMatchDetailsUseCase.cs`, `MatchesController.cs`, `ReservationStatusLookup.cs`, `IReservationStatusLookup.cs`, `MatchDetailsTests.cs`.
- **B2:** `ReleaseAsync` devolve `bool`; com 0 linhas afetadas o caso de uso faz rollback e lança `InvalidOperationException` (500, log com ids), sem esconder divergência. O contrato documenta que exige transação aberta e lock obtido, e não repete condições de abertura (quem decide é o caso de uso sob o lock). Teste de `ConfirmedCount = 0` com `Confirmed` na fixture.
- **B3:** nenhuma consulta rastreada de `MatchReservation` antes do `LockOccurrenceAsync`. A transição é `ExecuteUpdateAsync` condicional (`WHERE Id = @id AND Status = @esperado`, `UpdatedAt` atualizado) e exige 1 linha afetada; 0 linhas = estado mudou sob o lock → `409` do código correspondente.
- **I1:** lista com paginação offset/limit + `hasNextPage` (padrão ADR 0011), `status` inválido `400`, leitura permitida com ocorrência fechada, organizador aparece com `isOrganizer: true` e o front não oferece remover nele. `IUserDisplayNameLookup.GetDisplayNamesAsync(IReadOnlyCollection<Guid>)` (uma consulta); o N+1 deixa de ser aceito. Ordenação por `createdAt` do pedido, desempate por `Id`.
- **I3:** aprovar revalida a faixa etária (data de nascimento lida antes da transação, `ReservationAgeRules` sobre o `OccurrenceInfo` lido sob o lock) → `422 age-not-allowed`/`birth-date-required`. Aprovar **não** confere `ApprovalMode` (pendentes de partida que virou Automatic continuam aprováveis; teste).
- **I4 (premissa P-E, vetável, destacar na PR):** removido ou rejeitado pode pedir de novo (índice parcial da 0010); no modo automático volta a ser `Confirmed` na hora. Teste que documenta o comportamento.
- **I5 — ordem das checagens (fixa):** cancelar: 404 → 403 `not-reservation-owner` → já `Cancelled` = `200` idempotente → `Rejected`/`Removed` = `409 reservation-not-active` → `409 occurrence-closed`. Remover: 404 → 403 `not-organizer` → reserva do próprio organizador `409 cannot-remove-organizer` → não `Confirmed` `409 reservation-not-confirmed` → `occurrence-closed`. Aprovar/rejeitar: 404 → 403 → `409 reservation-not-pending` → `occurrence-closed` → (aprovar) idade → `TryConsume` (`Full` → `occurrence-full`, `Closed` → `occurrence-closed`, `NotFound` → 404). 404 de reserva: `reservation-not-found` (inclui reserva de outra ocorrência/partida). `not-organizer` reaproveitado de Matches; `detail` próprio para `occurrence-closed` das novas ações.
- **I6 (testes explícitos):** primeira confirmação de outro usuário congela o PATCH; remover/cancelar a última descongela; removido ou que cancelou deixa de receber `address`; organizador que cancela a própria reserva continua vendo o endereço e com PATCH livre; organizador que cancela, pede de novo (manual) e aprova a si mesmo é permitido.
- **I7 (front):** loading e erro da lista com "Tentar novamente"; após `409 reservation-not-pending|reservation-not-confirmed|occurrence-full|occurrence-closed` recarrega lista e detalhes; duplo clique tratado como "já processado" com recarga; botão de cancelar escondido quando a ocorrência está fechada (P-A); sem E2E de disputa concorrente pela UI (fica no teste de integração).
- **Invariante para o ADR 0014:** toda escrita em `MatchReservations` e em `ConfirmedCount` exige o lock da ocorrência; `Pending` de partida cancelada ou passada permanece `Pending` (P-B) e a 0012 precisa tratar isso.
- **Nits:** `BUSINESS.md` tem 7 regras; as relevantes são #2 e #4 (corrigir a referência a "#10/#11/#14" na PR/ADR); `SECURITY.md` passa a registrar que o organizador vê nomes de exibição de solicitantes e confirmados.
