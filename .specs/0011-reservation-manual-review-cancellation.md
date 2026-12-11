# 0011 — Manual review, cancellation & removal of reservations

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída — mesclada na `main` (PR #19)
- **Slug:** reservation-manual-review-cancellation
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-07
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; `.specs/0010-reservation-request-auto-approval-capacity.md`; `.docs/BUSINESS.md`

## 1. Escopo

### Dentro do escopo

- Organizador vê a lista de solicitações pendentes da própria partida.
- Organizador aprova uma solicitação pendente (confirma a vaga, respeitando a mesma trava de capacidade de `0010`).
- Organizador rejeita uma solicitação pendente.
- Participante cancela a própria reserva (pendente ou confirmada).
- Organizador remove um participante confirmado.
- Liberação de vaga ao cancelar/remover uma reserva confirmada.
- Bloqueio de aprovação/rejeição após a partida fechada ou cancelada (`BUSINESS.md`, regra #14).

### Fora do escopo

- Lista de espera — P1.
- Notificação por e-mail/in-app de qualquer uma dessas ações — P1.
- Telas agregadas de "Minhas Partidas" → `0012-my-matches`.

## 2. Contexto

Completa o ciclo de vida da reserva iniciado em `0010`: toda reserva precisa poder ser aprovada, rejeitada, cancelada ou removida, e toda vaga liberada precisa voltar a ficar disponível (`BUSINESS.md`, regras #10/#11).

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Organizador (aprova/rejeita/remove); participante (cancela a própria reserva) |
| Decisão ou ação que muda | Pedido pendente vira decisão definitiva; vaga ocupada pode voltar a ficar livre |
| Resultado esperado | Organizador consegue montar o time; participante consegue desistir sem travar a vaga para outros |
| Métrica de sucesso | % de partidas que fecham o time (`BUSINESS.md`) — depende de vagas liberadas corretamente |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Organizador vê solicitações pendentes da própria partida | Must | Given reservas pendentes numa partida, When o organizador abre a lista, Then vê todas elas, com dados do solicitante |
| R2 | Aprovar solicitação pendente | Must | Given uma reserva pendente e vaga disponível no momento da aprovação, When o organizador aprova, Then ela vira confirmada e consome a vaga |
| R3 | Aprovar sem vaga disponível | Must | Given uma reserva pendente mas a partida já atingiu a capacidade (por outras aprovações/confirmações entre o pedido e a aprovação), When o organizador tenta aprovar, Then é recusado com mensagem clara, sem exceder a capacidade |
| R4 | Rejeitar solicitação pendente | Must | Given uma reserva pendente, When o organizador rejeita, Then ela vira rejeitada, sem consumir vaga |
| R5 | Bloqueio após partida fechada/cancelada | Must | Given uma partida cancelada ou cuja ocorrência já passou, When o organizador tenta aprovar/rejeitar, Then é recusado |
| R6 | Participante cancela a própria reserva | Must | Given uma reserva (pendente ou confirmada) do próprio usuário, When ele cancela, Then ela vira cancelada; se estava confirmada, a vaga é liberada |
| R7 | Organizador remove um participante confirmado | Must | Given uma reserva confirmada de **outro** usuário, When o organizador remove, Then ela vira removida e a vaga é liberada. O organizador não pode "remover" a própria reserva confirmada por esta ação — se quiser deixar de participar da própria partida (mantendo-se como organizador), ele usa a ação de cancelamento (R6), igual a qualquer participante |
| R8 | Permissões | Must | Given um usuário que não é o organizador nem o dono da reserva, When tentar aprovar/rejeitar/cancelar/remover, Then é recusado (403) |
| R9 | **Concorrência na aprovação** | Must | Given duas reservas pendentes para a última vaga restante, When o organizador tenta aprovar ambas (ou duas chamadas concorrentes de aprovação chegam ao mesmo tempo), Then exatamente uma é confirmada e a outra é recusada por falta de vaga |

## 5. Fluxos e estados

- **Caminho feliz (aprovação):** organizador abre a lista de pendentes → aprova um pedido → solicitante vê "Você tá dentro!".
- **Caminho feliz (rejeição):** organizador rejeita → solicitante vê que o pedido foi rejeitado.
- **Caminho feliz (cancelamento):** participante cancela a própria reserva confirmada → vaga liberada, aparece disponível para outros.
- **Caminho feliz (remoção):** organizador remove um participante → vaga liberada.
- **Vazio:** lista de pendentes vazia mostra um estado dedicado ("nenhum pedido no momento"), não erro.
- **Carregando:** cada ação (aprovar/rejeitar/cancelar/remover) mostra carregando.
- **Erro:** aprovar sem vaga, agir após partida fechada, permissão negada — mensagens específicas.
- **Sucesso parcial:** não se aplica — cada ação é atômica.
- **Cancelamento/retry:** o próprio cancelamento É a ação; não há "desfazer" um cancelamento nesta spec (reabrir exigiria nova solicitação).

## 6. Acceptance Criteria

- [ ] Given uma reserva pendente com vaga disponível, When o organizador aprova, Then ela é confirmada e a vaga é consumida.
- [ ] Given uma reserva pendente sem vaga disponível no momento da aprovação, When o organizador tenta aprovar, Then é recusado.
- [ ] Given uma reserva pendente, When o organizador rejeita, Then ela vira rejeitada.
- [ ] Given uma reserva confirmada, When o participante cancela, Then a vaga volta a ficar disponível para outros.
- [ ] Given uma reserva confirmada de outro usuário, When o organizador remove, Then a vaga volta a ficar disponível.
- [ ] Given duas reservas pendentes disputando a última vaga, When ambas são aprovadas ao mesmo tempo, Then só uma é confirmada.
- [ ] Given um usuário sem permissão (nem organizador, nem dono da reserva), When tentar qualquer uma das ações acima, Then é recusado.

## 7. O que fazer

1. Endpoints: `POST /api/v1/matches/{id}/occurrences/{occId}/reservations/{reservationId}/approve`, `/reject`, `/cancel` (participante), `/remove` (organizador).
2. Reaproveitar a mesma trava transacional de capacidade de `0010` para a aprovação (R3/R9) — não é uma trava nova, é o mesmo mecanismo aplicado no ponto de aprovação em vez do ponto de solicitação automática.
3. Lógica de liberação de vaga ao cancelar/remover uma reserva confirmada.
4. Tela de "solicitações pendentes" para o organizador (lista por partida).
5. Ação de cancelar na tela de detalhes/minhas participações do participante; ação de remover na tela de gestão do organizador.

## 8. O que não fazer

- Não implementar lista de espera nem promoção automática dela.
- Não notificar por e-mail/in-app (P1).
- Não permitir que alguém além do organizador aprove/rejeite/remova, nem que alguém além do próprio usuário cancele a própria reserva.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Depende inteiramente de `0010` (estados de reserva, capacidade) já existir | Ordem do mapa já garante isso |
| Risco crítico | Mesma classe de risco de concorrência de `0010` (R9) — aprovar duas pendentes para a última vaga | Reaproveitar literalmente o mesmo mecanismo transacional de `0010`, não reimplementar uma segunda trava diferente |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** testes de integração cobrindo aprovação com/sem vaga, rejeição, cancelamento, remoção, permissões, e o teste de concorrência na aprovação (R9).
- **Evidência esperada:** suíte de testes passando, incluindo o teste de concorrência.
- **Comportamento observável:** vaga liberada por cancelamento/remoção aparece disponível na listagem (`0007`/`0008`) imediatamente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Ao rejeitar pedidos pendentes em massa quando a partida é cancelada (consequência de R5 em outra direção): rejeitar automaticamente todas as pendentes de uma partida cancelada, ou deixá-las "órfãs" | Baixo — nenhuma tela as mostraria de qualquer forma, já que a partida está cancelada | Não | **Respondida pelo default conservador (premissa P-B, 2026-12-07), vetável pelo Bruno:** as pendentes de partida cancelada ou passada permanecem `Pending` (não são rejeitadas em massa); aprovar/rejeitar nelas devolve `409 occurrence-closed`; a spec 0012 precisa tratar. Reverter exige mudar só `CancelMatchUseCase`. Ver `.adrs/0014-ciclo-de-vida-da-reserva-transicoes-sob-lock.md` |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Décima primeira spec do épico `p0-core-mvp`, Fase 2 |
| 2026-12-05 | R7 esclarecido: organizador não remove a própria reserva por esta ação, usa cancelamento (R6) | Gap descoberto durante o refinamento de `0010`/`0011`: desde que o organizador conta como participante confirmado (`0010` R12), era preciso deixar claro qual ação ele usa para deixar de jogar na própria partida |
| 2026-12-07 | Decisões da implementação registradas (plano `.plans/0011-reservation-manual-review-cancellation-plan.md`, ADR 0014 `proposto`): **P-A** cancelar e remover só com a ocorrência aberta (`409 occurrence-closed`; cancelar reserva já `Cancelled` segue idempotente); **P-B** pendentes de partida cancelada ficam `Pending` (resposta à pergunta §11); **P-C** a lista mostra só nome de exibição; **P-D** sem rate limit nas ações; **P-E** removido ou rejeitado pode pedir de novo (índice único parcial da 0010; no modo automático volta a `Confirmed`) | Premissas vetáveis pelo Bruno, destacadas na PR; nenhuma exige migration |
| 2026-12-07 | Ordem fixa das checagens: aprovar/rejeitar `404 reservation-not-found` → `403 not-organizer` → `409 reservation-not-pending` → `409 occurrence-closed` → (aprovar) `422` de idade → `409 occurrence-full`; cancelar `404` → `403 not-reservation-owner` → já `Cancelled` `200` → `409 reservation-not-active` → `409 occurrence-closed`; remover `404` → `403 not-organizer` → `409 cannot-remove-organizer` → `409 reservation-not-confirmed` → `occurrence-closed`. Aprovar revalida a faixa etária e não confere o `ApprovalMode` atual | Plano, revisão do Advisor (I3/I5); reflete o código |
| 2026-12-07 | `GET /api/v1/matches/{id}` ganha `myReservationId`, `isOrganizer` e `myLastOutcome` (`Rejected`/`Removed`/`null`) | Necessário para o botão de cancelar, o painel do organizador e o aviso da §5 sem expor `userId` (Advisor B1) |
| 2026-12-07 | Lista de solicitações/participantes paginada com `page`/`pageSize` (padrão 20, máx. 50, `hasNextPage`, sem `totalCount`), no lugar de `offset`/`limit` e do teto de 100 itens do plano inicial; `status=` vazio equivale a `Pending`; `IUserDisplayNameLookup.GetDisplayNamesAsync` em lote (sem N+1) | Seguir o padrão de paginação do projeto (ADR 0011); Advisor I1 |
| 2026-12-07 | Rótulo do botão do participante "Cancelar vaga" (microcopy do `BRAND.md`); copy do painel do organizador escrita pelo Dev, ainda não conferida contra o `BRAND.md`; mensagens `422` de idade na aprovação reaproveitam os textos "Sua idade..." da 0010 | Vetáveis; registradas no ADR 0014 |
