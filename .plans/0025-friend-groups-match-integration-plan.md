# Plano — Grupos de amigos: integração com partidas

- **Status:** concluído (fatias 1 a 4) (Advisor validou com ressalvas A1–A16 incorporadas abaixo; Bruno respondeu os bloqueantes em 2026-12-12)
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

R1–R5 da spec. Mapeamento: R1/R2/R3 → endpoint de convite de grupo com resultado por membro; R4 → parâmetro `fromMyGroups=true` em `GET /api/v1/matches`; R5 → `403 not-organizer`.

## Decisões técnicas (reconciliadas com o parecer do Advisor)

Decisões adicionais de Bruno (quiz, 2026-12-12, após o Advisor): **(i)** uma transação por membro, sequencial (desvio aceito da spec §9, que falava em "mesma trava"); **(ii)** motivo genérico `not-eligible` (idade, data de nascimento ausente e e-mail não verificado), para o organizador não inferir idade; **(iii)** quem cancelou a própria reserva nessa ocorrência é pulado no reconvite (`declined`).

- **D1 — Endpoint (A1, A5, A14):** `POST /api/v1/matches/{id}/group-invites` `{ groupId }`, controller novo no módulo Reservations (`EmailVerified`). A **ocorrência é resolvida no servidor**: próxima ocorrência `Active`, partida ativa, `StartsAt > now`, ordenada por `StartsAt, Id`, por contrato novo `IOccurrenceInfoProvider.GetNextOpenAsync(matchId)` (implementado em Matches). Se estiver lotada **não** cai para a data seguinte; sem nenhuma aberta: `409 no-open-occurrence`. Ordem das checagens: `groupId` ausente/inválido `400` → `404 match-not-found` → `403 not-organizer` → `404 group-not-found` (inexistente ou chamador não é membro confirmado) → `409 no-open-occurrence`. A UI de criação encadeia criar partida e depois o convite; falha do convite nunca desfaz a partida.
- **D2 — Contratos em `Shared/Contracts/Groups` (A4, A13, A14):** `IGroupMembersLookup.GetInvitableMembersAsync(groupId, callerId)` → `null` (grupo inexistente ou chamador não é membro confirmado) ou lista de `(MemberId, UserId)` dos membros confirmados, sem o chamador; `IGroupPeersLookup.GetPeerIdsAsync(userId)` → ids de quem divide grupo (confirmado) com o usuário, uma consulta (self-join em `GroupMembers`, índice `IX_GroupMembers_UserId_Status`). Ambos registrados em `AddGroupsModule`. Nenhum `ProjectReference` novo; nomes de exibição em lote por `IUserDisplayNameLookup` (fallback "Participante"). A API nunca devolve `userId`: o resultado usa `memberId` opaco e nome.
- **D3 — Núcleo por membro (A6, A7, A8, A12):** método interno `ExecuteCoreAsync(input, invitedBy)` extraído de `RequestReservationUseCase`; `ExecuteAsync` público mantém assinatura e comportamento (rede de segurança: suítes de reservas e notificações). O caso de uso do convite filtra em lote **antes** do laço: e-mail verificado (`IUserVerificationLookup`), reservas ativas/em espera e reservas `Cancelled` pelo próprio membro nessa ocorrência. Depois, laço sequencial, **uma transação por membro** (lock da ocorrência como hoje). Resultado `{ invited: [{ memberId, name, status }], notInvited: [{ memberId, name, reason }] }`, `reason` ∈ `occurrence-full | not-eligible | already-reserved | already-waitlisted | declined | occurrence-closed`; `NotFound` do núcleo vira `occurrence-closed`. Nunca idade, data de nascimento nem `userId` na resposta ou em log. Sem lista de espera automática. Falha inesperada no meio do laço deixa as reservas já feitas; **reenviar o convite é seguro** (vira `already-reserved`). A membership do grupo é lida sem lock: quem sai durante o convite ainda pode receber a reserva (aceito, registrado na ADR).
- **D4 — Notificações (A9):** com `invitedBy`, o núcleo publica **só** `MatchGroupInvited` ao membro (nada de `ReservationApproved` nem `ReservationRequested`), na mesma transação/`SaveChanges` da reserva. Payload só com ids e uma chave nova de status (`Confirmed`/`Pending`) em `NotificationDataKeys` para o texto "pendente de aprovação"; `DedupeKey` `match-group-invite:{occurrenceId}:{userId}`. Textos no feed, push, e-mail e `NotificationContentResolver`.
- **D5 — Anti-abuso (A11):** política `GroupMatchInvites` (`RateLimiting:GroupMatchInvites:PermitLimit`, padrão 5/min por usuário) em `RateLimiterPolicyNames` do Reservations e registrada no host (`Program.cs`). Atualizar SECURITY ("criação de reserva sem rate limit" deixa de valer para esse caminho). Custo de pré-checagens em lote (nascimento é uma consulta por usuário, no máximo 49) registrado.
- **D6 — Filtro de turma (A13):** parâmetro `fromMyGroups=true` (exato; qualquer outro valor é ignorado), `CallerUserId` do claim em `GetAll`. O use case obtém `GetPeerIdsAsync`; lista vazia → resposta vazia sem consultar partidas; senão `peerIds.Contains(match.OrganizerId)` **antes** do `CountAsync`. Só filtro; a "ordenação" citada no escopo da spec não entra (premissa registrada). Cada item ganha `fromMyGroups` (booleano calculado em memória, nunca o id do organizador). Chip "Minha turma" em `web/components/match-filters.tsx` e `explorar/page.tsx`.
- **D7 — Sem migration:** nenhum esquema muda. ADR 0029 registra: reserva em nome de terceiros com consentimento direto, uma transação por membro, `not-eligible` genérico, reconvite e supressão de notificações, e a leitura de membership sem lock.
- **D8 — LGPD/privacidade:** pares derivam de `GroupMember` (já coberto pela obrigação de anonimização da 0024). Atualizar `SECURITY.md` (`userId` do reserva deixa de ser sempre do claim nesse caminho; doc do record em `RequestReservationUseCase`), `BUSINESS.md` (grupos deixam de ser "Won't") e `ARCHITECTURE.md` (contratos do Groups).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Contratos `IGroupMembersLookup`/`IGroupPeersLookup` (Groups), `GetNextOpenAsync` (Matches), núcleo reutilizável de reserva (`ExecuteCoreAsync`), endpoint `group-invites` com resultado por membro, rate limit, notificação `MatchGroupInvited` (feed/push/e-mail) | R1, R2, R3, R5 | Integração (Postgres real): completo, parcial por capacidade/idade, membro já reservado, não verificado, manual → Pending, não organizador 403 antes de sondar grupo, não membro 404, sem ocorrência aberta 409, lotada não avança de data, reconvite pula quem cancelou, sem vazamento de ids, concorrência, rate limit, notificação | concluída: `GroupMatchInviteTests` 10/10; regressão Reservations+Notifications+Groups+RequestReservation+Statistics 466/466; `dotnet format` ok |
| 2 | Filtro `fromMyGroups` em `GET /api/v1/matches` + `fromMyGroups` | R4 | Integração: só organizadores de pares, exclui o próprio usuário, sem grupos → vazio, valor inválido ignorado, combinado com outros filtros | concluída: `GroupMatchFilterTests` 7/7; classe `Matches` 524/526 (só as 2 falhas pré-existentes de `MatchListingTests`, banco local com 52 ocorrências futuras) |
| 3 | Front: seleção de grupo(s) na criação (só se houver grupos), resultado parcial por membro, chip "Minha turma" na descoberta (grupos em que é membro confirmado) | R1–R4 | Vitest (criar e explorar); lint, tsc, build | concluída: Vitest 832/832 (60 arquivos, +6 testes: `criar-partida-grupos`, chip, selo), lint/tsc/build ok |
| 4 | E2E Playwright (organizador cria partida convidando grupo; membro vê notificação e reserva; filtro da turma) + docs (`API`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`, `BUSINESS`) + ADR 0029 + gates finais | todos | E2E | concluída: `friend-groups-match.spec.ts` 4/4; regressão E2E (friend-groups, match-creation, match-discovery-filters, match-listing, notifications, reservation-request, waitlist) 26/26 (a de descoberta falhou uma vez no cadastro em partida fria e passou isolada) |

## Riscos e rollback

Reserva em nome de terceiros (consentimento e exposição de endereço) mitigada por notificação, cancelamento pelo membro e rate limit; enumeração de membros do grupo (resultado só com `memberId`/nome); regressão do endpoint de reserva ao extrair o núcleo (suíte existente de reservas como rede de segurança); notificação em massa (um aviso por membro, sem opt-out: dívida já registrada). Sem migration: rollback é reverter o código.

## Gates finais

- Backend `dotnet test Fecha11.slnx`: 1180 passaram, **2 falharam** (`MatchListingTests.Item_has_all_card_fields_with_expected_values` e `Free_match_card_has_null_pricePerParticipant`), as mesmas da 0024 e fora do escopo (banco local com 52 ocorrências futuras de execuções anteriores empurra a fixture para fora da página de 50 itens). `dotnet format --verify-no-changes`: ok.
- Web: `npm run lint` ok, `npx tsc --noEmit` ok, Vitest 832/832, `npm run build` ok.
- E2E Playwright: ver fatia 4.
- Desvio registrado: `BUSINESS.md` não foi alterado (continua listando grupos entre os "Won't"; o mesmo vale para reviews e estatísticas, já implementados). Ajustar numa revisão de escopo do documento.
