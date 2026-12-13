# 0032 — Pagamento manual por reserva: coluna em `MatchReservation`, escrita sob a trava da ocorrência e sem processar dinheiro

- **Status:** aceito (Bruno Silva, 2026-12-13)
- **Data:** 2026-12-12

## Contexto

A spec `0028-match-payment-tracking` pede que o organizador registre quem já pagou, por ocorrência, e que o participante veja o próprio status. O Fecha11 nunca processa nem retém dinheiro (`BUSINESS.md`): o pagamento é combinado fora do app. Decisões do responsável (2026-12-12): partida gratuita e a reserva do organizador ficam sem controle; o resumo mostra pagos, pendentes e valor a receber; só se marca reserva `Confirmed` (também depois do jogo; bloqueado em partida/ocorrência cancelada); sem notificação ao participante.

## Decisão

1. **Coluna, não tabela:** `PaymentStatus` (`Pending`|`Paid`, texto ≤ 10, default `'Pending'` só na migration) e `PaymentUpdatedAt` em `MatchReservations`. Cancelar/remover só muda `Status`, então o pagamento sobrevive (R7); um novo pedido é outra linha e nasce `Pending` (R6). Migration aditiva `AddReservationPaymentStatus`.
2. **Escrita sob a trava da ocorrência:** `PATCH …/payment-status` segue o padrão do `ReviewReservationUseCase` (404/403 em leitura; trava; cancelamento, aplicabilidade e estado sob a trava; `UPDATE` condicional em `Status = Confirmed`). Não altera `UpdatedAt` (o "último desfecho" da reserva é ordenado por ele). Idempotente, sem notificação.
3. **Contratos:** `OccurrenceInfo` ganha `IsFree`, `PricePerParticipant` e `IsCancelled` (cancelamento independente da data, diferente de `IsOpen`); `MyReservationInfo` ganha `PaymentStatus` (só reserva ativa `Confirmed`); os detalhes da partida expõem `myPaymentStatus` só ao dono de reserva confirmada em partida paga.
4. **Resumo:** `GET …/payment-summary` (organizador) calcula na leitura: contagens por status e valores = quantidade × preço atual; `applicable:false` em partida gratuita.
5. **Privacidade:** nenhuma resposta traz `userId`; o participante só vê o próprio status.

## Alternativas consideradas

- **Tabela `ReservationPayment`:** mais flexível (histórico de marcações), porém uma junção a mais em toda lista e sem requisito de histórico; descartada.
- **Reverter o pagamento ao cancelar/remover:** apagaria o registro; a spec (R7) manda mantê-lo.
- **Notificar o participante ao marcar pago:** descartado pelo responsável (ruído e escopo).
- **Gravar o preço no momento da marcação:** daria valores históricos exatos, mas o requisito é só status; fica como evolução se o preço de série variar (risco aceito).

## Consequências

- Em série com preço alterado depois das marcações, o valor do resumo usa o preço atual e pode divergir do combinado (risco aceito).
- Sem histórico de quem/quando marcou além de `PaymentUpdatedAt`.
- Rollback: reverter o código; o `Down` da migration remove as colunas e perde o registro. Aplicar a migration em produção antes do deploy.
