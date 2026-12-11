# Plano — Match Waitlist

- **Status:** concluído — mesclado na `main` (PR #23); histórico anterior: em implementação (código e testes concluídos; revisão final do Advisor: APROVADO COM AJUSTES, aplicados; PR a abrir). B1 resolvida pelo responsável; Advisor: ajustes incorporados em "Revisão do Advisor", que prevalece sobre o texto acima quando divergir
- **Slug:** match-waitlist
- **Spec:** `.specs/0017-match-waitlist.md`
- **Data:** 2026-12-11
- **Branch:** `feat/0017-match-waitlist`, criada de `feat/0014-match-occurrence-independent-editing` (48ddd42; PR #22 ainda aberto — PRs encadeados). O PR terá base `feat/0014-...` enquanto o #22 não for mesclado; depois de mesclado, base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo. Exceção a `RULES.md` §10/§2.8 registrada aqui, como nas specs 0010–0014.

## Contexto

`MatchReservation` já modela o status `Waitlisted` (varchar(20); sem produtor, ADR 0014 item 1). Hoje: o índice único parcial `UX_MatchReservations_UserId_OccurrenceId_Active` cobre só `Pending`/`Confirmed` (Waitlisted **não** é "ativa"); `RequestReservationUseCase` em modo automático lotado responde `409 occurrence-full` (0010 R6); em modo manual lotado ainda cria `Pending` sem consumir vaga; `ReviewReservationUseCase` aprova via `TryConsumeAsync` sob `LockOccurrenceAsync` com transição `ExecuteUpdateAsync` condicional; `/me/reservations` exclui `Waitlisted` (I1, ADR 0015); `IReservationStatusLookup.GetMyReservationAsync` ignora `Waitlisted`; o organizador lista `?status=Pending|Confirmed` (FIFO `CreatedAt, Id`); front: `isFull` desabilita "Time completo" só no automático.

## Objetivo

Permitir entrar na lista de espera de uma ocorrência lotada, o organizador ver a fila (FIFO) e convidar manualmente (Waitlisted → Confirmed atômico com a mesma trava de capacidade), e o usuário sair da fila — sem promoção automática, sem notificação e **sem migration**.

## Não-objetivos

Promoção automática; notificação (0018/0019); limite de tamanho da fila (premissa da spec: sem limite); rejeitar/remover alguém da fila pelo organizador (spec só prevê convidar e sair); mostrar a espera em `/me/reservations`; posição na fila.

## Usuários e permissões

Entrar/sair: usuário autenticado com e-mail verificado (policy `EmailVerified`), só da própria reserva (`UserId` do claim). Ver a fila e convidar: só o organizador da partida (`not-organizer` 403). `404` para recursos inexistentes/de outra partida.

## Requisitos e regras desta implementação

**Rotas** (base `api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`):

| Rota | Efeito |
|---|---|
| `POST .../waitlist` | usuário entra na fila (cria `Waitlisted`) |
| `POST .../{reservationId}/invite` | organizador convida (Waitlisted → Confirmed) |
| `POST .../{reservationId}/cancel` (existente) | passa a aceitar `Waitlisted` (usuário sai da fila) — substituído pela seção Revisão do Advisor (ação leave) |
| `GET ...?status=Waitlisted` (existente) | fila do organizador, FIFO `CreatedAt, Id` (estende o filtro; sem rota nova) |

**Entrar (R1, R2, R7):** transação → **`LockOccurrenceAsync` primeiro** (ADR 0014 item 2) → revalidar sob lock: ocorrência não aberta → 409 `occurrence-closed`; **não lotada** (`ConfirmedCount < TotalCapacity`) → 409 `seats-available` ("há vaga; peça normalmente"); já tem reserva `Pending`/`Confirmed` → 409 `already-reserved`; já tem `Waitlisted` → 409 `already-waitlisted` (checagem sob o lock substitui o índice, que não cobre `Waitlisted`; todas as escritas em reservas passam pelo lock, então a checagem é segura); organizador não entra na fila da própria partida (já é Confirmed). Elegibilidade igual à da solicitação (data de nascimento/idade → 422 `birth-date-required`/`age-not-allowed`, também sob lock), para não deixar inelegível na fila. Cria `Waitlisted` **sem** `TryConsume` e **sem** tocar `ConfirmedCount`. Vale em modo automático e manual (R1: "automática ou manual já no limite"); em manual lotado a solicitação normal (`Pending`) continua aceita como na 0010 — a espera é uma alternativa opt-in. `RequestReservationUseCase` passa a recusar com 409 `already-waitlisted` quem já está na fila (R7); `occurrence-full` do automático segue igual (o front oferece o botão da espera).

**Convidar (R4, R5):** só organizador; transação → lock → estado atual sob lock; transição `ExecuteUpdateAsync` condicional `WHERE Id AND Status = 'Waitlisted'` (0 linhas → rollback + 409 `reservation-not-waitlisted`), **depois** de `TryConsumeAsync` (Full → 409 `occurrence-full`, Closed → 409 `occurrence-closed`, sem exceder capacidade); idade/data de nascimento do convidado revalidadas sob o lock (422 deixa a pessoa na fila, rollback); mesma estrutura do Approve (reaproveitar o fluxo/helper, não reimplementar). Não confere o modo de aprovação atual (como o Approve, ADR 0014). A escolha do convidado é livre (não precisa ser o primeiro).

**Sair (R6):** `Cancel` de `Waitlisted` só pelo dono; `Waitlisted → Cancelled` condicional; **não** chama `ReleaseAsync` nem toca `ConfirmedCount`; permitido mesmo com ocorrência fechada/cancelada (não há efeito na vaga) — premissa P-3; idempotente como o cancel atual.

**Leituras:** `GET ...?status=Waitlisted` aceito (400 para outros valores continua); `GetMatchDetails` expõe `myReservationStatus = "Waitlisted"` e `myReservationId` para o dono (contrato `IReservationStatusLookup`/`ActiveReservationStatus` passa a conhecer `Waitlisted`; atenção a quem consome o lookup: Request/Details); `lastOutcome` inalterado; `/me/reservations` **continua excluindo** `Waitlisted` (premissa P-4; o convidado aparece em Confirmadas sem mudança); `OccurrencePendingCountLookup` continua só `Pending`; `HasConfirmedOtherThanAsync` continua só `Confirmed` (fila não congela edição); edição/cancelamento de partida/ocorrência (0014) deixam a fila intacta (P-B do ADR 0014).

**Front:** (1) detalhes: lotada (`availableSlots === 0`) mostra, além de "Time completo" (automático) / "Quero jogar" (manual), o botão "Entrar na lista de espera" (testid `match-details-join-waitlist`) para quem não tem reserva; com `myReservationStatus === "Waitlisted"` mostra o banner "Você está na lista de espera" (`match-details-waitlist-banner`) e o botão "Sair da lista de espera" com confirmação inline (reusa cancel); erros em PT (`already-waitlisted`, `seats-available` → recarrega e oferece "Quero jogar", 401 login com retorno, 403, 422 idade/nascimento, 409 occurrence-closed); (2) painel do organizador: terceira aba "Lista de espera" (`organizer-tab-waitlisted`), estado vazio "Ninguém na espera ainda.", linhas FIFO com "Convidar" (testid `reservation-invite-{id}`), desabilitado quando não há vaga, erros `occurrence-full`/`reservation-not-waitlisted`/422 em PT tratados como estado obsoleto com recarga; confirmação de sucesso.

## Contratos de dados

**Sem migration.** O índice único parcial não inclui `Waitlisted` (decisão: checagem sob lock em vez de alterar o índice — alterar o índice seria mudança de esquema em reservas/capacidade = pendência bloqueante, DEVELOPMENT.md). Novos problem types: `already-waitlisted`, `seats-available`, `reservation-not-waitlisted` (409); reaproveita `occurrence-full`, `occurrence-closed`, `already-reserved`, `not-organizer`, `age-not-allowed`, `birth-date-required`. `.docs/DATA.md` cita uma entidade `MatchWaitlist` separada que não existe: corrigir (a espera é um status de `MatchReservation`).

## Decisões e premissas

| Item | Estado | Observação |
|---|---|---|
| Espera = status `Waitlisted` em `MatchReservation` (sem entidade nova, sem migration) | decidido pela spec | |
| P-1: espera é opt-in por rota própria (`POST .../waitlist`); `POST .../reservations` não muda (automático lotado segue `409 occurrence-full`) | premissa não confirmada, vetável | Alternativa: entrar automaticamente no 409; ambígua com a spec ("pode escolher") |
| P-2: espera permitida em manual lotado (R1) sem alterar a solicitação `Pending` normal da 0010 | premissa não confirmada, vetável | Mantém o comportamento aceito da 0010 |
| P-3: sair da fila é permitido mesmo com ocorrência fechada/cancelada | premissa não confirmada, vetável | Sem efeito na vaga |
| P-4: `/me/reservations` continua excluindo `Waitlisted` (usuário vê a espera na tela da partida); convidado aparece em Confirmadas | premissa não confirmada, vetável | Mudar exigiria contrato novo; fora da spec |
| P-5: elegibilidade (idade/nascimento) é exigida já na entrada e revalidada no convite | premissa não confirmada, vetável | Evita fila com inelegíveis |
| P-6: entrada recusada se há vaga (`seats-available`) | premissa não confirmada, vetável | Evita furar fila: com vaga, pede-se normalmente |
| P-7: `already-waitlisted` impede solicitar de novo enquanto estiver na fila (R7) | decidido pela spec | |
| P-8: sem limite de tamanho da fila; sem rejeitar/remover da fila pelo organizador; sem posição | premissa da spec / não-objetivo | |
| Concorrência | decidido | Toda escrita sob `LockOccurrenceAsync` primeiro; convite = Approve com `expected = Waitlisted`; testes com lock externo |

## Abordagem

1. Back: contrato/lookup (`Waitlisted`), `JoinWaitlist` e `Invite`, `Cancel` de `Waitlisted`, `Request` recusa `already-waitlisted`, `GET status=Waitlisted`, detalhes.
2. Front: detalhes (entrar/banner/sair) e painel do organizador (aba, convidar).
3. Docs, ADR 0018, mapa P1, revisão final do Advisor.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1a | Back: contrato/lookup com `Waitlisted`, `OccurrenceInfo` com capacidade, entrar na espera, `Request` recusa `already-waitlisted`, `GET status=Waitlisted`, detalhes | R1, R2, R3, R7 | Integração: entrar (automático e manual lotados), FIFO, ordem de checagens, `seats-available`, `already-reserved`/`already-waitlisted`, idade/nascimento, ocorrência fechada; **entrar × entrar** (mesmo usuário, N repetições: 1 `Waitlisted`, sem 500); `Request` × entrar; `Waitlisted` sem endereço nos detalhes; JSON sem PII | concluída — 795 testes verdes finais (49 novos em WaitlistTests/WaitlistConcurrencyTests cobrem 1a e 1b), format só 5 WHITESPACE pré-existentes, banco vazio |
| 1b | Back: convidar, sair (`leave`) e toda a concorrência | R4, R5, R6 | Integração: convite com vaga/sem vaga/não-organizador/`reservation-not-waitlisted`/escolher o 2º/422 mantém na fila e contador intacto; sair (contador intacto, some da fila, `/me/reservations` Canceladas, ocorrência fechada, `leave` depois do convite → 409 e segue Confirmed); concorrência com lock externo: dois convites pela última vaga (1 Confirmed + 1 Full), convite × aprovar, convite × solicitar, convite × sair, cancelar ocorrência × entrar/convidar, sem deadlock | concluída — ver 1a (mesma execução de 792 testes; concorrência: entrar×entrar 10 reps, dois convites pela última vaga, convite×aprovar, ×solicitar, ×sair nas duas ordens, cancelar ocorrência×entrar/convidar) |
| 2 | Front: detalhes e painel do organizador | UI da spec §7.6 | Vitest (botão, banner, sair, erros, aba, convidar, estados vazio/carregando/erro); E2E Playwright: lotar → entrar na espera → organizador vê a fila → libera vaga → convida → convidado confirmado em Minhas Participações; sair da fila | concluída — Vitest 617 verdes (40 arquivos, 3 execuções seguidas); E2E 16 arquivos passando um a um (64 testes), lint+tsc+build ok; E2E: `waitlist` 3/3 (fluxo completo, sair da lista, manual lotada), reservation-request 6/6, reservation-review 5/5, match-details 6/6, my-matches 6/6 e os demais 10 arquivos verdes por arquivo (Postgres temporário 5440); 1 ciclo de correção (rota do convite no painel) (contagens a preencher pelo orquestrador) |
| 3 | Docs + ADR 0018 + mapa P1 + revisão do Advisor | — | revisão final do Advisor; gates completos | concluída (documentação): `.adrs/0018-lista-de-espera-como-status-de-reserva.md` (`proposto`), `.adrs/README.md`, nota no ADR 0014, `.docs/{API,DATA,ARCHITECTURE,SECURITY,QA,TESTING,DESIGN_SYSTEM,BUSINESS}.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0017-match-waitlist.md`, notas em `.plans/0010-*`, `.plans/0012-*`, `.specs/0012-*`; revisão final: APROVADO COM AJUSTES, aplicados |

## Arquivos previstos

`src/Modules/Reservations/Application/{JoinWaitlistUseCase,InviteFromWaitlistUseCase (ou ação no ReviewReservationUseCase),RequestReservationUseCase,ReviewReservationUseCase,ListReservationsUseCase,ReservationStatusLookup}.cs`, `Presentation/Controllers/ReservationsController.cs`, DI; `src/Shared/Contracts/Reservations/IReservationStatusLookup.cs`; `src/Modules/Matches/Application/GetMatchDetailsUseCase.cs`/controller (tipo do status); testes em `src/Tests/Fecha11.Api.Tests/Reservations/` e `Matches/`; `web/app/matches/[id]/match-details-view.tsx`, `web/components/organizer-reservations-panel.tsx`, `web/tests`, `web/e2e`; `.docs/{API,DATA,ARCHITECTURE,SECURITY,QA,TESTING,BUSINESS}.md`, `.adrs/0018-*.md`, `.plans/p1-mvp-completion-breakdown.md`, `.specs/0017-*.md`.

## Testes

Integração com Postgres real em banco vazio dedicado (`fecha11_test0008`, nunca `fecha11_dev`; se a 5432 estiver ocupada, Postgres temporário na 5440 + `ConnectionStrings__Fecha11Db` e `FECHA11_TEST_DB_CONNECTION`); concorrência com lock externo (modelo `ReviewReservationConcurrencyTests`); Vitest; Playwright por arquivo (flake de `confirmar-email` documentado). Regressão obrigatória: reservas (0010/0011), `/me/*`, detalhes, edição/cancelamento (0013/0014).

## Riscos e rollback

- Regra mais crítica do produto (capacidade): convite reaproveita `TryConsume` e a transição condicional; teste de duas aprovações/convites simultâneos pela última vaga.
- Ausência do índice para `Waitlisted`: duplicata só é impedida pela checagem sob lock (todas as escritas passam pelo lock; coberto por teste de concorrência `entrar × entrar`).
- Rollback = reverter o commit (sem migration; linhas `Waitlisted` já criadas continuam inofensivas: ignoradas por todas as leituras exceto a fila).

## Critério de pronto

Acceptance Criteria da spec §6 atendidos e testados; regressões verdes; ADR 0018 `proposto`; docs atualizados (inclusive correção do `MatchWaitlist` em `DATA.md`); revisão final do Advisor; PR aberto (sem merge).

## Perguntas abertas

Nenhuma bloqueante (RULES §8) **desde que** não se altere o índice/esquema; P-1 a P-8 alteram só comportamento reversível por código. A validar pelo Advisor: se P-1/P-2 (e a coexistência de `Pending` com espera em manual lotado) exigem decisão do responsável.

## Respostas do responsável (2026-12-11) — B1 resolvida

- **Manual lotado:** só a lista de espera na tela. O front trata o manual lotado como lotado (mostra só "Entrar na lista de espera", sem "Quero jogar"); a **API continua aceitando `Pending` no manual lotado como na 0010** (contrato e testes da 0010 inalterados). Substitui P-2: não há "dois caminhos" na UI.
- **Confirmadas (reversíveis só por código):** (1) entrada opt-in por rota própria, `occurrence-full` do automático continua; (2) quem está na fila não pode "pedir" (R7: precisa sair da fila e pedir, ou esperar o convite); (3) quem sai da fila aparece em Minhas Participações > Canceladas (R6, `reason: Cancelled`); (4) elegibilidade exigida ao entrar e revalidada no convite.

## Revisão do Advisor (2026-12-11) — incorporada (prevalece sobre o texto acima)

- **Rotas (A1):** seguem a spec §7.4, todas sob `.../reservations`: `POST waitlist` (entrar), `POST waitlist/{reservationId}/invite`, `POST waitlist/{reservationId}/leave`; `GET ...?status=Waitlisted`. O `cancel` existente **não** passa a aceitar `Waitlisted`.
- **A2:** teste obrigatório **entrar × entrar** (mesmo usuário, dois `POST waitlist` em paralelo, N repetições): exatamente 1 `Waitlisted`, o outro `already-waitlisted`, sem 500. Evolução futura registrada no ADR: incluir `Waitlisted` no filtro do índice único (migration) quando surgir escritor fora do lock.
- **A3:** `ReservationStatusLookup`: prioridade Pending/Confirmed → Waitlisted → `lastOutcome` (null com Waitlisted); XML-doc do enum e do `MatchesController`; tipos TS `"Pending" | "Confirmed" | "Waitlisted" | null` (view, testes Vitest, e2e); só `GetMatchDetailsUseCase` consome o lookup (Request/Review não); endereço só com `== Confirmed` (teste: `Waitlisted` sem `address`).
- **A4:** quem sai da fila (`Waitlisted → Cancelled`) aparece em `/me/reservations` seção Cancelled com `reason: Cancelled` (decisão do responsável); o plano antigo dizia "leituras inalteradas": falso para este caso; testar. `Waitlisted` ativa continua excluída.
- **A5:** `Request`: depois do `LockOccurrenceAsync` e antes de idade/`TryConsume`, `AnyAsync(Status == Waitlisted)` → 409 `already-waitlisted` (o atalho sem lock pode ter a mesma checagem, mas não substitui a de dentro do lock).
- **A6:** `OccurrenceInfo` (`Shared/Contracts/Matches/OccurrenceInfo.cs`) ganha `TotalCapacity` e `ConfirmedCount`, preenchidos em `OccurrenceInfoProvider` (único construtor; `LockOccurrenceAsync` relê depois da trava); `seats-available` lê sob o lock.
- **A7:** ação própria **`Leave`** no `ReviewReservationUseCase` com esperado `Waitlisted`; se o estado não for `Waitlisted` → 409 `reservation-not-waitlisted` (front recarrega e mostra "Vaga confirmada"); não chama `IsOpen` nem `ReleaseAsync` (sair com ocorrência fechada permitido, P-3); só o dono (`not-reservation-owner`).
- **A8 — ordem ao entrar:** 404 `match-not-found` → 409 `occurrence-closed` → 409 `already-reserved` → 409 `already-waitlisted` → 422 idade/nascimento → 409 `seats-available`. Convidar: 404 `reservation-not-found` → 403 `not-organizer` → (sob lock) `reservation-not-waitlisted` → `occurrence-closed` → 422 → `occurrence-full`. Sair: 404 → 403 `not-reservation-owner` → 409.
- **A9:** sem regra especial "organizador não entra": vale a mesma regra do `Request` (já `Confirmed` → `already-reserved`).
- **A10:** `CreatedAt` da entrada lido **depois** do lock (FIFO = ordem de serialização); desempate por `Id` já existe.
- **A11:** `JoinWaitlistUseCase` novo; convidar e sair como ações `Invite`/`Leave` no `ReviewReservationUseCase` (estendem `IsExpectedStatus`, o outcome de estado inválido, a leitura da data de nascimento e `TryConsume` para `Approve or Invite`): reaproveitamento literal da spec §9.
- **A12 — front detalhes:** tratar `Waitlisted` explicitamente em `reserveLabel`, `canCancel`, `reserveDisabled` (não aparece "Cancelar vaga"; aparece o banner da fila e "Sair da lista"); banner escondido/"Partida encerrada" se `isClosed`; `already-waitlisted` no POST de reserva recarrega (como `already-reserved`); após `occurrence-full` mostrar o botão da espera; manual lotado mostra só o botão da espera (resposta do responsável); com `Waitlisted` e `availableSlots > 0`, sugerir "Há vaga: saia da lista e peça"; textos conforme BRAND.md.
- **A13 — front painel:** `OrganizerReservationsPanel` recebe `availableSlots`; `reservation-not-waitlisted` em `STALE_CODES`; tipos `ReservationTab`/`ReservationAction` ampliados (aba "Lista de espera", ação `invite`).
- **A14 — docs:** corrigir `MatchWaitlist` inexistente em `DATA.md` (l.26/42), `ARCHITECTURE.md:97`; `DATA.md:125/129`, `API.md:174` ("sem lista de espera"), `ARCHITECTURE.md:14/42/78`; ADR 0018 substitui em parte o item 1 do ADR 0014 ("`Waitlisted` sem produtor"); comentário do `OccurrenceFullProblem` e mensagem do 400 do `status` em `ReservationsController`.
- **A15:** fatia 1 dividida em 1a/1b (tabela acima); testes adicionais: `Waitlisted` sem endereço, `/me/reservations` depois de sair, 422 no convite mantém na fila, convite × aprovar, cancelar ocorrência × entrar; E2E verifica que o contador não muda ao sair.
- **Observações:** O1 (sair com ocorrência fechada contraria o padrão P-A do ADR 0014; registrar; `Waitlisted` de ocorrência encerrada fica órfã como a P-B); O3 (R7: quem está na fila fica em desvantagem sobre quem está fora; decidido pelo responsável); e-mail verificado do convidado não é revalidado (mesmo padrão do Approve; registrar no ADR); O4 sem limite/posição; O6 rollback sem migration está correto.
