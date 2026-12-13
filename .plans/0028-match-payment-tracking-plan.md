# Plano — Controle manual de pagamento por ocorrência

- **Status:** concluído (PR #39 mesclado) (decisões de produto confirmadas por Bruno em 2026-12-12; Advisor validou sem bloqueantes de produto; ajustes A1–A8 abaixo prevalecem)
- **Spec:** `.specs/0028-match-payment-tracking.md`
- **Branch:** `feat/0028-match-payment-tracking`
- **ADR:** 0032 (proposto, na fatia 3)

## Contexto

O Fecha11 nunca processa nem retém dinheiro. O organizador combina o pagamento fora do app (dinheiro, Pix) e só **registra** quem já pagou, por ocorrência. O participante vê o próprio status. Não há notificação, gateway, cobrança nem lembrete.

## Decisões de Bruno (quiz de 2026-12-12)

1. **Partida gratuita:** o controle **não existe** (sem status, sem resumo; a API recusa marcar).
2. **Reserva do organizador:** **não entra** (sem status, fora das contagens; a API recusa marcar).
3. **Resumo e regras:** pagos, pendentes e **valor a receber** (pendentes × preço por participante). Só se marca reserva `Confirmed`; permitido também depois do jogo; ocorrência/partida cancelada continua consultável, **sem novas marcações**.
4. **Aviso ao participante:** **não** há notificação; ele só vê o status na partida.

Premissa não confirmada (baixo impacto, Bruno decide): texto do aviso "O pagamento acontece fora do app. O Fecha11 só registra o status informado pelo organizador."

## Requisitos

R1–R7 da spec. Critério extra: partida gratuita e linha do organizador sem controle (decisões 1 e 2).

## Decisões técnicas

- **D1 Dado:** coluna em `MatchReservations` (não tabela própria): `PaymentStatus` (`Pending`|`Paid`, texto ≤ 10, `NOT NULL`, default `'Pending'`) e `PaymentUpdatedAt` (nulo). Migration aditiva `AddReservationPaymentStatus` (backfill implícito pelo default). Como cancelar/remover só muda `Status`, o pagamento **sobrevive** (R7); nova reserva do mesmo usuário é outra linha e nasce `Pending` (R6).
- **D2 Contrato Matches→Reservations:** `OccurrenceInfo` ganha `IsFree`, `PricePerParticipant` (decimal?) e `IsCancelled` (partida ou ocorrência não ativa, independente da data). Único ponto de construção: `OccurrenceInfoProvider`.
- **D3 Marcar:** `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/{reservationId}/payment-status`, corpo `{ "status": "Paid" | "Pending" }`, `EmailVerified`, idempotente, `200 { reservationId, paymentStatus }`. Ordem dos erros: `400 invalid-payment-status` → `404` (ocorrência/reserva inexistente ou de outra ocorrência) → `403 not-organizer` → `409 payment-not-applicable` (partida gratuita ou reserva do organizador) → `409 reservation-not-confirmed` → `409 occurrence-cancelled`. Escrita sob `UPDATE` condicional de uma linha (`WHERE Id AND Status='Confirmed'`) para não vencer corrida com cancelamento/remoção.
- **D4 Lista:** `GET .../reservations?status=Confirmed` ganha `paymentStatus` por item (`null` quando não aplicável: gratuita, organizador, outro status).
- **D5 Resumo:** `GET .../reservations/payment-summary` (organizador): `{ applicable, pricePerParticipant, paidCount, pendingCount, amountPaid, amountPending }`; `applicable:false` (zeros) em partida gratuita. Só conta `Confirmed` não organizador. 403/404 como a lista.
- **D6 Participante:** `MyReservationInfo` ganha `PaymentStatus?` (enum compartilhado `ReservationPaymentStatus`, só para reserva ativa `Confirmed`); `GetMatchDetailsUseCase` expõe `myPaymentStatus` só quando `!isFree && !isOrganizer && Confirmed`, senão `null`.
- **D7 Privacidade:** a lista do organizador continua sem `userId`; o participante só vê o **próprio** status.
- **D8 Front:** painel do organizador (aba Confirmados): resumo + selo + botão "Marcar como pago"/"Marcar como pendente" (carregando por linha, erro); detalhe da partida: linha "Pagamento: pago/pendente" para o participante; aviso de pagamento fora do app nos dois lugares.

## Ajustes do Advisor

- **A1 Fatias verticais:** reorganizadas abaixo (marcar/reverter com UI; resumo com card; participante; E2E+docs).
- **A2 Trava:** o `PATCH` segue o `ReviewReservationUseCase`: 404 e 403 em leitura `AsNoTracking`; abre transação; `IOccurrenceSeatGate.LockOccurrenceAsync`; sob a trava confere `IsCancelled`, aplicabilidade e status; `UPDATE` condicional `WHERE Id AND Status='Confirmed'`. (Cancelar ocorrência/partida não muda o status das reservas, só trava as ocorrências.)
- **A3 `UpdatedAt` intocado:** o `PATCH` grava só `PaymentStatus` e `PaymentUpdatedAt` (o desfecho "último status" ordena por `UpdatedAt`); teste dedicado.
- **A4 Enum/migration:** `ReservationPaymentStatus { Pending = 0, Paid = 1 }`, `HasConversion<string>().HasMaxLength(10)`, propriedade inicializada em `Pending` e default `'Pending'` só na migration; sem `HasDefaultValue` no modelo.
- **A5 Contratos:** campos novos documentados com `<param>`; `myPaymentStatus` só com reserva ativa `Confirmed`.
- **A6 R6/R7:** nova reserva é outra linha (nasce `Pending`); convidado da espera (`Waitlisted`→`Confirmed`) segue `Pending`; teste dedicado.
- **A7 Privacidade:** nenhuma resposta traz `userId`; logs só com ids.
- **A8 Premissa (preço):** os valores do resumo usam o preço atual da partida; numa série com preço alterado depois, o valor pode divergir do combinado (registrado como risco aceito).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Marcar/reverter ponta a ponta: coluna + migration `AddReservationPaymentStatus`, `OccurrenceInfo` (`IsFree`, `PricePerParticipant`, `IsCancelled`), `PATCH payment-status`, `paymentStatus` na lista, `lib/payments.ts`, selo e botões no painel do organizador (com aviso de pagamento fora do app) | R1, R2, R5, R6, R7, decisões 1–3 | integração `Reservations/PaymentTrackingTests` (marcar/reverter/idempotência, 403, 404 cruzado, gratuita/organizador/não confirmado/cancelada 409, `UpdatedAt` intocado, sobrevive a cancelar/remover, nova reserva e convidado da espera pendentes, corrida com cancelamento) + Vitest do painel | concluída — `PaymentTrackingTests` 16/16; regressão Reservations/Matches 286 (1 teste de formato JSON da lista atualizado: novo campo `paymentStatus`); Vitest 862/862; eslint/tsc limpos; `dotnet format` ok |
| 2 | Resumo: `GET payment-summary` + card de resumo no painel | R4 | integração (contagens e valores, gratuita `applicable:false`, organizador excluído, 403/404) + Vitest | concluída — `PaymentTrackingTests` 19/19 (3 novos do resumo); Vitest `organizer-payment` 8/8; tsc/eslint limpos |
| 3 | Participante vê o status: `MyReservationInfo.PaymentStatus`, `myPaymentStatus` nos detalhes e linha "Pagamento" na tela da partida | R3 | integração em `Matches` + Vitest (`match-details`) | concluída — `PaymentTrackingTests` 21/21 (2 novos); `MatchDetailsTests` 12/12 (campo `myPaymentStatus` no formato); Vitest 2 novos em `match-details-reservation-review`; tsc/eslint/format limpos |
| 4 | E2E Playwright (organizador marca/reverte; participante vê; gratuita sem controle) + docs (`API`, `DATA`, `SECURITY`, `TESTING`, `QA`, `ARCHITECTURE`) + ADR 0032 + gates finais | todos | E2E | concluída — E2E `match-payment-tracking` 5/5; regressão E2E (reservation-review/request, match-details, waitlist, direct-messages) 25/25; docs e ADR 0032 (proposto) |

## Riscos e rollback

- Confusão com pagamento real: aviso explícito na UI (D8).
- Migration aditiva; rollback: reverter o código (o `Down` remove as duas colunas, perdendo o registro).
- Aplicar a migration em produção antes do deploy do back-end.

## Gates finais

| Gate | Resultado |
|---|---|
| `dotnet test Fecha11.slnx` | 1247 passaram / 3 falharam na rodada completa: 2 pré-existentes (`MatchListingTests`, banco local com 52 ocorrências futuras) e `MatchSeriesTests.Details_of_single_match_are_unchanged_regression_with_one_occurrence` (travava o conjunto exato de campos dos detalhes; atualizado para incluir `myPaymentStatus` e reexecutado: 33/33) |
| `dotnet format Fecha11.slnx --verify-no-changes` | ok |
| `npx eslint .`, `npx tsc --noEmit` | limpos |
| `npx vitest run` | 867/867 |
| `npm run build` | ok |
| E2E Playwright | `match-payment-tracking` 5/5; regressão 25/25 |
