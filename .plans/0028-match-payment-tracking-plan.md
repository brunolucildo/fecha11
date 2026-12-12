# Plano — Controle manual de pagamento por ocorrência

- **Status:** em implementação (decisões de produto confirmadas por Bruno em 2026-12-12; validação do Advisor: ver "Ajustes do Advisor")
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

(preenchido após a validação)

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Back: coluna + migration, contrato `OccurrenceInfo`, `PATCH payment-status`, `paymentStatus` na lista, `payment-summary` | R1, R2, R4, R5, R6, R7, decisões 1–3 | integração `Reservations/PaymentTrackingTests` (marcar/reverter/idempotência, não organizador 403, gratuita/organizador/não confirmado/cancelada 409, 404 cruzado, sobrevive a cancelar/remover, nova reserva pendente, resumo, corrida com cancelamento) | pendente |
| 2 | Participante vê o status: `MyReservationInfo`, `myPaymentStatus` nos detalhes | R3 | integração em `Matches` (participante, pendente, organizador/gratuita nulo) | pendente |
| 3 | Front: `lib/payments.ts`, painel do organizador (resumo, selo, botões), detalhe da partida; Vitest | R1–R4, aviso | Vitest; lint, tsc, build | pendente |
| 4 | E2E Playwright + docs (`API`, `DATA`, `SECURITY`, `TESTING`, `QA`, `ARCHITECTURE`) + ADR 0032 + gates finais | todos | E2E | pendente |

## Riscos e rollback

- Confusão com pagamento real: aviso explícito na UI (D8).
- Migration aditiva; rollback: reverter o código (o `Down` remove as duas colunas, perdendo o registro).
- Aplicar a migration em produção antes do deploy do back-end.

## Gates finais

(a preencher)
