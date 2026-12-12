# 0029 — Convite de grupo a uma partida: reserva em nome de terceiros, uma transação por membro e filtro "minha turma"

- **Status:** aceito (Bruno Silva, 2026-12-12)
- **Data:** 2026-12-12

## Contexto

A spec `0025-friend-groups-match-integration` pede que o organizador convide um grupo inteiro para a partida (cada membro vira uma reserva, respeitando o modo de aprovação) e que a descoberta tenha o filtro "minha turma". Até aqui nenhum caminho criava reserva para outra pessoa (`userId` sempre do claim, ARCHITECTURE/SECURITY), toda escrita de reserva toma antes o lock da ocorrência (ADR 0014) e a listagem de partidas vive em Matches (não há módulo Discovery com lógica). Módulos só referenciam `Shared` (ADR 0003/0008).

## Decisão

1. **Reserva em nome de terceiros, com consentimento direto** (Bruno, 2026-12-12): o convite cria a reserva no modo da partida (automático → `Confirmed`, manual → `Pending`), sem novo status nem migration. O membro é avisado (`MatchGroupInvited`) e pode cancelar pela rota normal. Em automático o membro confirmado passa a ver o endereço completo (regra 5 do BUSINESS).
2. **Endpoint no Reservations:** `POST /api/v1/matches/{id}/group-invites` `{ groupId }`. A ocorrência é a **próxima aberta**, resolvida no servidor por `IOccurrenceInfoProvider.GetNextOpenAsync` (contrato novo, implementado em Matches); lotada não cai para a data seguinte. Quem convida é o organizador que é **membro confirmado** do grupo. Ordem: 404 partida, 403 organizador, 404 grupo, 409 sem data aberta.
3. **Uma transação por membro** (desvio aceito da spec, que falava em "mesma trava"): sequencial, cada membro reaproveita o núcleo de `RequestReservationUseCase` (`ExecuteForGroupInviteAsync`, mesma trava da ocorrência, idade e capacidade). Lock curto e sucesso parcial; um membro recusado nunca desfaz os demais. Falha inesperada no meio deixa as reservas já feitas e reenviar é seguro (vira `already-reserved`).
4. **Privacidade do resultado:** só `memberId` opaco e nome. Idade, data de nascimento ausente e e-mail não verificado viram o motivo genérico `not-eligible`, para o organizador não inferir idade ajustando min/max. Quem cancelou a própria reserva nessa ocorrência é pulado (`declined`).
5. **Notificações:** com convite de grupo o núcleo publica só `MatchGroupInvited` ao membro (nada de `ReservationApproved` nem `ReservationRequested` ao organizador), na mesma transação da reserva, com `DedupeKey` `match-group-invite:{occurrenceId}:{userId}` e o fato não pessoal `reservationStatus`.
6. **Contratos em `Shared/Contracts/Groups`:** `IGroupMembersLookup` (membros confirmados com `memberId`, `null` se o chamador não é membro) e `IGroupPeersLookup` (quem divide grupo com o usuário). Nenhum `ProjectReference` novo.
7. **Filtro de turma:** `fromMyGroups=true` (exato) em `GET /api/v1/matches`; lista de pares vazia responde vazio sem consultar partidas; o filtro entra antes do `CountAsync`. Cada item ganha o booleano `fromMyGroups`, nunca o id do organizador. Só filtro (sem nova ordenação).
8. **Rate limit** `GroupMatchInvites` (padrão 5/min por usuário), pois uma chamada gera até 49 reservas.
9. **Leitura da membership sem lock:** quem sai do grupo durante o convite ainda pode receber a reserva; aceito.

## Alternativas consideradas

- **Convite que o membro precisa aceitar:** mais respeitoso, mas exige novo status, fluxo e migration; descartado por Bruno.
- **Uma transação para o grupo todo:** lock longo, refatoração maior do núcleo e um erro desfaz todos; descartado.
- **Convidar todas as ocorrências da série:** membros x datas em uma chamada e mais notificações; fica só a próxima.
- **Motivos específicos de elegibilidade:** mais claros, mas vazam a faixa etária; descartado.

## Consequências

- O organizador pode reservar vaga para amigos sem que eles ajam; a mitigação é a notificação, o cancelamento pelo próprio membro e o rate limit.
- Notificação em massa (um aviso por membro, sem opt-out): dívida já registrada.
- Sem migration; rollback = reverter o código.
