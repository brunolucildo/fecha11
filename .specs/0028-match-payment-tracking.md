# 0028 — Match payment tracking

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (mesclada)
- **Slug:** match-payment-tracking
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0006-match-creation.md`, `.specs/0011-reservation-manual-review-cancellation.md`

## 1. Escopo

### Dentro do escopo

- Organizador marca cada participante confirmado como "pago" ou "pendente" por ocorrência.
- Participante vê o próprio status de pagamento na partida.
- Resumo para o organizador (quantos pagaram, quanto falta).

### Fora do escopo

- Qualquer processamento real de dinheiro (gateway, cobrança, estorno) — confirmado por Bruno como fora do escopo desta versão.
- Cobrança automática ou lembrete de pagamento pendente — não pedido (poderia ser um evento futuro de `0018`, não implementado aqui).

## 2. Contexto

"Pagamentos" no `ROADMAP.md` (P2), confirmado por Bruno como controle manual — o Fecha11 nunca processa ou retém dinheiro do participante; só ajuda o organizador a controlar quem já pagou (em dinheiro, Pix, etc., combinado fora do app).

## 3. Necessidade de negócio

| Item                     | Descrição                                                                    |
| ------------------------ | ---------------------------------------------------------------------------- |
| Usuário/papel afetado    | Organizador (controla); participante (vê o próprio status)                   |
| Decisão ou ação que muda | Organizador não precisa de planilha/caderno à parte para saber quem já pagou |
| Resultado esperado       | Status de pagamento por participante, por ocorrência                         |
| Métrica de sucesso       | % de ocorrências pagas com status atualizado pelo organizador                |

## 4. Requisitos

| ID  | Requisito                         | Prioridade | Critério de aceite                                                                                                                                                                                                                                                                                                                               |
| --- | --------------------------------- | ---------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| R1  | Marcar participante como pago     | Must       | Given um participante confirmado numa ocorrência, When o organizador marca como "pago", Then o status é salvo                                                                                                                                                                                                                                    |
| R2  | Marcar como pendente (reverter)   | Must       | Given um participante marcado como pago por engano, When o organizador reverte para "pendente", Then o status volta                                                                                                                                                                                                                              |
| R3  | Participante vê o próprio status  | Must       | Given uma reserva confirmada, When o participante abre a partida, Then vê se está marcado como pago ou pendente                                                                                                                                                                                                                                  |
| R4  | Resumo do organizador             | Must       | Given uma ocorrência com participantes confirmados, Then o organizador vê quantos pagaram e quantos faltam                                                                                                                                                                                                                                       |
| R5  | Só o organizador marca            | Must       | Given um usuário que não é o organizador, When tentar marcar o status de outro, Then é recusado                                                                                                                                                                                                                                                  |
| R6  | Novo participante começa pendente | Must       | Given uma reserva recém-confirmada, Then o status de pagamento inicial é "pendente"                                                                                                                                                                                                                                                              |
| R7  | Status sobrevive ao cancelamento  | Must       | Given um participante marcado como pago que depois cancela a própria reserva (ou é removido, `0011`), Then o status de pagamento registrado não é apagado nem revertido automaticamente — fica como registro histórico; qualquer acerto (ex.: devolução combinada fora do app) é responsabilidade do organizador, não automatizado por esta spec |

## 5. Fluxos e estados

- **Caminho feliz:** organizador recebe o pagamento combinado fora do app (dinheiro/Pix) → marca o participante como pago na tela de gestão.
- **Vazio:** ocorrência sem nenhum participante confirmado ainda não mostra a lista de pagamento (nada a mostrar).
- **Carregando:** marcar/reverter status mostra carregando.
- **Erro:** tentativa de marcar status de participante de outra partida — recusado.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** organizador pode reverter o status a qualquer momento (R2).

## 6. Acceptance Criteria

- [ ] Given um participante confirmado, When o organizador marca como pago, Then o status muda e o participante vê a mudança.
- [ ] Given um status marcado por engano, When revertido, Then volta a pendente.
- [ ] Given um usuário que não é organizador, When tentar marcar o status de alguém, Then é recusado.
- [ ] Given uma nova reserva confirmada, Then ela começa como "pendente".

## 7. O que fazer

1. Campo de status de pagamento em `MatchReservation` (ou tabela própria `ReservationPayment`, decisão de implementação) — "pago"/"pendente", sem valor monetário processado.
2. Endpoint `PATCH .../reservations/{id}/payment-status`.
3. UI: resumo de pagamento na gestão da ocorrência (organizador) e indicador no detalhe da partida (participante).

## 8. O que não fazer

- Não integrar gateway de pagamento algum.
- Não cobrar nem reter dinheiro do participante.
- Não permitir que alguém além do organizador altere o status.

## 9. Riscos e dependências

| Tipo        | Descrição                                                                              | Mitigação                                                                                                              |
| ----------- | -------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0006` (preço da partida existir) e `0011` (reservas confirmadas existirem) | Ordem do mapa já garante isso                                                                                          |
| Risco       | Usuário pode confundir este controle manual com um pagamento real processado pelo app  | Deixar explícito na UI que o pagamento acontece fora do app; o Fecha11 só registra o status informado pelo organizador |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo marcar/reverter status, visibilidade do participante, e a restrição de permissão.
- **Evidência esperada:** suíte de testes passando; status real mudando via UI entre organizador e participante de teste.
- **Comportamento observável:** marcar como pago aparece imediatamente para o participante.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                     | Impacto | Bloqueante? | Quem decide |
| ----------------------------------------------------- | ------- | ----------- | ----------- |
| Texto exato de aviso de "pagamento fora do app" na UI | Baixo   | Não         | Bruno       |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                | Motivo                                                                                                           |
| ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                              | Nona spec do épico `p2-future`                                                                                   |
| 2026-12-12 | Decisões de Bruno: partida gratuita e reserva do organizador sem controle; resumo com valor a receber (pendentes × preço); só `Confirmed`, permitido após o jogo e bloqueado em cancelada; sem notificação ao participante | Quiz da execução (`implement-me`), ver `.plans/0028-match-payment-tracking-plan.md`                              |
| 2026-12-05 | Adicionado R7: status de pagamento sobrevive ao cancelamento/remoção da reserva                                                                                                                                            | Gap real: não estava claro se o status era apagado/revertido quando a reserva mudava de estado depois de marcada |
