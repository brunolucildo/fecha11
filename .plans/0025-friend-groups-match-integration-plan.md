# Plano — Grupos de amigos: integração com partidas

- **Status:** rascunho (aguardando validação do Advisor)
- **Slug:** friend-groups-match-integration
- **Spec:** `.specs/0025-friend-groups-match-integration.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0025-friend-groups-match-integration` (a partir da `main` em `7f0065a`, com 0024 mesclada)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante para tudo.

## Contexto

A 0024 entregou grupos (módulo `Groups`). A 0025 os torna úteis: o organizador convida um grupo inteiro para a partida e a descoberta ganha o filtro "minha turma". Não existe módulo `Discovery` com lógica (ARCHITECTURE.md): a listagem é `GET /api/v1/matches` em `ListMatchesUseCase` (Matches). Reserva é por ocorrência, `userId` sempre vem do claim, e toda escrita de reserva/contador toma antes o lock da ocorrência (`IOccurrenceSeatGate`, ADR 0014). Hoje nenhum caminho cria reserva para terceiros: este é um caminho novo. Elegibilidade existente: só idade (`ReservationAgeRules`) e e-mail verificado; não há checagem de nível.

## Decisões de Bruno (quiz de 2026-12-12)

- **Consentimento:** reserva direta no modo da partida (automático → `Confirmed`, manual → `Pending`), sem novo status; o membro pode cancelar pela rota normal. Em automático, o membro confirmado passa a ver o endereço completo (regra 5 do BUSINESS).
- **Recorrência:** o convite vale só para a **próxima ocorrência** (a primeira futura e não cancelada); as demais o membro reserva normalmente.
- **Quem convida:** o organizador da partida que é **membro confirmado** do grupo (não só o criador). Quem não é membro: `404 group-not-found`; quem não é organizador: `403 not-organizer`.
- **Notificações:** suprimir o `ReservationRequested` ao organizador nos pedidos causados por ele; cada membro convidado recebe uma notificação nova `MatchGroupInvited` ("{organizador} convidou você para {partida}", link da partida). Em modo manual, o membro é avisado de que o pedido está pendente de aprovação.

## Requisitos

R1–R5 da spec. Mapeamento: R1/R2/R3 → endpoint de convite de grupo com resultado por membro; R4 → parâmetro `minhaTurma=true` em `GET /api/v1/matches`; R5 → `403 not-organizer`.

## Decisões técnicas (a validar pelo Advisor)

- **D1 — Endpoint no módulo Reservations** (dono da criação de reserva): `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/group-invite` `{ groupId }` (ou ocorrência "próxima" resolvida no servidor a partir de `{id}`; a decidir na fatia 1). A UI de criação encadeia: cria a partida, depois chama o convite para cada grupo escolhido. Falha do convite nunca desfaz a partida.
- **D2 — Contratos em `Shared`:** `IGroupMembersLookup` (Groups) com `GetInvitableMembersAsync(groupId, callerId)` → `null` se grupo inexistente ou chamador não é membro confirmado, senão ids dos membros confirmados (exclui o chamador); `IGroupPeersLookup`/método `GetPeerIdsAsync(userId)` → ids de quem divide algum grupo (membro confirmado) com o usuário, sem o próprio. Nunca expor `userId` na API: o resultado por membro usa `memberId` opaco (do Groups) ou nome de exibição, nunca id, e-mail ou idade.
- **D3 — Processamento por membro:** uma transação por membro reaproveitando a lógica de `RequestReservationUseCase` (extrair um núcleo reutilizável que receba `userId` explícito, sem alterar o comportamento do endpoint atual), sequencialmente; falha de um membro (cheio, idade, já reservado, aguardando, e-mail não verificado, sem data de nascimento) não aborta os demais. Resultado: `{ invited: [...], notInvited: [{ memberId, name, reason }] }` com `reason` em `occurrence-full | age-not-allowed | birth-date-required | already-reserved | already-waitlisted | not-verified`. Sem lista de espera automática.
- **D4 — Supressão da notificação ao organizador:** parâmetro do núcleo (`NotifyOrganizer = false`) e notificação nova `MatchGroupInvited` ao membro (payload só com ids; nome da partida/organizador resolvidos na leitura, como nas demais).
- **D5 — Anti-abuso:** política de rate limit própria (`RateLimiting:GroupMatchInvites:PermitLimit`, padrão 5/min por usuário), pois uma chamada gera até 49 reservas.
- **D6 — Filtro de turma:** `minhaTurma=true` (exato, ignora valor inválido como os demais filtros), `CallerUserId` vindo do claim; o use case resolve `GetPeerIdsAsync` e filtra `match.OrganizerId in peers`. Sem lista de pares, sem alterar ordenação (só filtro; "ordenação" da spec não entra: premissa registrada). Resposta ganha o booleano `fromMyGroups` por item (nunca o id do organizador). Chip "Minha turma" em `web/components/match-filters.tsx` e `explorar/page.tsx`.
- **D7 — Sem migration:** nenhum esquema muda (sem coluna de origem na reserva). Nova constante de notificação e política de rate limit apenas. ADR 0029 registra o caminho de reserva em nome de terceiros, o consentimento direto e a supressão de notificação.
- **D8 — LGPD/privacidade:** a lista de pares é derivada de `GroupMember` (já coberto pela obrigação de anonimização da 0024). Quem deixa o grupo deixa de ser par; reservas já criadas permanecem.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Contratos `IGroupMembersLookup`/`GetPeerIdsAsync` (Groups), núcleo reutilizável de reserva, endpoint de convite de grupo com resultado por membro, rate limit, notificação `MatchGroupInvited` (feed/push/e-mail) | R1, R2, R3, R5 | Integração (Postgres real): completo, parcial por capacidade/idade, membro já reservado, não verificado, manual → Pending, não organizador 403, não membro 404, sem vazamento de ids, concorrência, rate limit, notificação | pendente |
| 2 | Filtro `minhaTurma` em `GET /api/v1/matches` + `fromMyGroups` | R4 | Integração: só organizadores de pares, exclui o próprio usuário, sem grupos → vazio, valor inválido ignorado, combinado com outros filtros | pendente |
| 3 | Front: seleção de grupo(s) na criação (só se houver grupos), resultado parcial por membro, chip "Minha turma" na descoberta | R1–R4 | Vitest (criar e explorar); lint, tsc, build | pendente |
| 4 | E2E Playwright (organizador cria partida convidando grupo; membro vê notificação e reserva; filtro da turma) + docs (`API`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`, `BUSINESS`) + ADR 0029 + gates finais | todos | E2E | pendente |

## Riscos e rollback

Reserva em nome de terceiros (consentimento e exposição de endereço) mitigada por notificação, cancelamento pelo membro e rate limit; enumeração de membros do grupo (resultado só com `memberId`/nome); regressão do endpoint de reserva ao extrair o núcleo (suíte existente de reservas como rede de segurança); notificação em massa (um aviso por membro, sem opt-out: dívida já registrada). Sem migration: rollback é reverter o código.
