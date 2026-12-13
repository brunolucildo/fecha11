# Plano — Mensagem direta (DM) 1:1

- **Status:** concluído (Advisor validou sem bloqueantes de produto; ajustes A1–A15 abaixo; PR #38 mesclado)
- **Spec:** `.specs/0027-direct-messages.md`
- **Branch:** `feat/0027-direct-messages` (a partir de `main` @ `c7c5e85`; o commit de aceite da ADR 0030 foi levado junto)
- **ADR previsto:** 0031 (módulo `Messages`, destinatário por contexto compartilhado, denúncia com evidência, aviso agregado)

## Contexto

DM 1:1 entre usuários, independente de partida, com bloqueio e denúncia desde o início. Hoje nenhuma resposta da API expõe o `userId` de terceiros, não há perfil público e a `UserReport` só existe em `DATA.md` (sem tabela, sem módulo de moderação: `Administration` está vazio). O módulo `Chat` (spec 0026, ADR 0030) é o molde: polling por cursor, trava por linha, aviso agregado, texto nulo = removido.

## Decisões de Bruno (quiz de 2026-12-12)

1. **Quem fala com quem:** só por **contexto compartilhado**: o organizador de uma partida (alvo `matchId`), um membro confirmado de um grupo do qual o chamador também é membro confirmado (alvo `groupId` + `memberId`) e um participante de uma partida do próprio organizador (alvo `matchId` + `reservationId`). O destinatário é identificado por id opaco; nunca `userId`. Isso **substitui a premissa** da spec ("qualquer usuário com qualquer outro") e dispensa perfil público.
2. **Denúncia:** criar a tabela mínima `UserReports` (sem tela de moderação); o texto denunciado é preservado como evidência.
3. **Avisos:** aviso agregado como no chat (uma notificação por conversa até abrir; feed e push, sem e-mail, sem texto); tela atualiza sozinha a cada ~10 s.

## Requisitos

R1–R7 da spec, mais: R8 (premissa nova) iniciar só por contexto compartilhado; R9 aviso agregado.

## Decisões técnicas (a validar pelo Advisor)

- **D1 Módulo `Messages`** (`src/Modules/Messages`, só referencia `Shared`). Tabelas: `Conversations` (`Id`, `UserLowId`/`UserHighId` com `Low < High`, índice único do par → iniciar é idempotente, `CreatedAt`, `LastMessageAt`), `ConversationMessages` (`Id` bigint identity, `ConversationId`, `AuthorId`, `Text` varchar(2000) nulo = removida, `CreatedAt`), `ConversationReadStates` (`(ConversationId, UserId)`, `NoticePending`, `LastSeenAt`, `LastReadMessageId`), `UserBlocks` (`(BlockerId, BlockedId)`, `CreatedAt`), `UserReports` (`Id`, `ReporterId`, `ReportedUserId`, `ConversationId`, `Reason` ≤ 500 nulo, `EvidenceJson` com as últimas ≤ 20 mensagens, `CreatedAt`, único `(ReporterId, ConversationId)` → denunciar de novo é idempotente). FKs só no host (`Cascade` de mensagens/estados/denúncias para a conversa; `Restrict` para `AspNetUsers`). Migration `AddDirectMessages`, aditiva.
- **D2 Alvo da conversa** (`POST /api/v1/conversations`, corpo `{ kind, matchId?, groupId?, memberId?, reservationId? }`): `MatchOrganizer` usa `IOccurrenceInfoProvider.GetNextOpenAsync(matchId)` (já devolve o `OrganizerId`); `GroupMember` usa `IGroupMembersLookup.GetInvitableMembersAsync` (já exclui o chamador e devolve `null` se ele não é membro); `MatchParticipant` usa contrato novo `IReservationOwnerLookup` (Reservations: reserva → `OccurrenceId`, `UserId`, status ativo) + `IOccurrenceSummaryLookup` para checar `matchId` e `OrganizerId == chamador`. Todo contexto inválido, inexistente, sem acesso, ou que leva a alguém que bloqueou o chamador, dá o mesmo `404 target-not-found`; falar consigo mesmo → `400 cannot-message-self`. O contexto só é exigido **para iniciar**; depois a conversa existe por si e só o bloqueio a limita.
- **D3 Acesso à conversa** a cada requisição: chamador é um dos dois da linha; senão `404 conversation-not-found` (idêntico para inexistente e alheia).
- **D4 Envio** em transação com a linha da conversa travada (`FOR NO KEY UPDATE`): serializa envios (ordem do `Id` = ordem de commit), torna exata a checagem de bloqueio e a atualização de `LastMessageAt`. Ordem: 404, bloqueio (`409 message-not-sent` genérico para o bloqueado; `409 blocked-by-me` para quem bloqueou), `400 invalid-message`.
- **D5 Leitura** como no chat: `?after=&before=&limit=` (padrão 50, máximo 100), `Cache-Control: no-store`, resposta `{ counterpartName, blockedByMe, canWrite, items:[{id,isMine,text,createdAt}], hasMore }`. Abrir zera o aviso e avança `LastReadMessageId`. `blockedByMe` é o único sinal de bloqueio exposto (nunca "foi bloqueado por").
- **D6 Lista** `GET /api/v1/conversations`: até 50, por `LastMessageAt` desc, `{ id, counterpartName, lastMessageAt, preview (≤ 80), unread, blockedByMe }`; `unread` = existe mensagem do outro com `Id > LastReadMessageId`.
- **D7 Bloqueio** `PUT`/`DELETE /api/v1/conversations/{id}/block` (bloqueia/desbloqueia o outro participante; 204, idempotente). Mensagens antigas continuam legíveis. Iniciar conversa com quem bloqueou o chamador → `404 target-not-found`.
- **D8 Denúncia** `POST /api/v1/conversations/{id}/report` `{ reason? }` → grava `UserReports` com a evidência (≤ 20 últimas mensagens, autor `reporter`/`reported`) e responde 201 (200 se já denunciada). Sem leitura nem tela de moderação nesta spec.
- **D9 Aviso agregado** igual ao do chat: no envio, `UPDATE` condicional atômico em `ConversationReadStates` do destinatário (`NoticePending` falso e `LastSeenAt` nulo ou velho, janela 30 s) e, só se mudou, `INotificationPublisher.Publish(DirectMessage)`; ator = autor (o resolver mostra "Nova mensagem de {nome}"); push genérico ("Você tem uma nova mensagem"); link `/mensagens/{conversationId}`; sem e-mail (conjunto de tipos sem e-mail do publisher). Chave nova `NotificationDataKeys.ConversationId` e comparação dela no `IsPendingDuplicate`.
- **D10 Texto**: mesma higienização do chat (cópia própria no módulo, sem referenciar `Chat`), 1–2000.
- **D11 Rate limit**: `DmMessages` (20/min), `DmReads` (60/min), `DmActions` (10/min: iniciar, bloquear, desbloquear, denunciar).
- **D12 Front**: `/mensagens` (lista) e `/mensagens/[id]` (conversa, polling 10 s, bloquear/desbloquear, denunciar); pontos de entrada: "Enviar mensagem ao organizador" na tela da partida (não organizador), "Mensagem" por participante no painel do organizador e por membro na tela do grupo; link "Mensagens" no cabeçalho/perfil. Abrir conversa vinda do aviso do feed.
- **D13 LGPD** (obrigação da futura exclusão de conta, documentada): `Text = NULL` nas mensagens do titular, apagar estados de leitura e bloqueios; as evidências de `UserReports` são retidas para moderação (retenção a definir com a administração).

## Ajustes do Advisor (prevalecem sobre D1–D13)

- **A1 Iniciar ignora bloqueio:** com contexto válido, `POST /conversations` cria ou devolve o par sempre igual (o bloqueio só age no envio). O `404 target-not-found` fica só para contexto inválido, inexistente ou sem acesso. Substitui o trecho de D2/D7 sobre 404 por bloqueio. Teste: o JSON bruto do POST e do GET da conversa é idêntico para bloqueado e não bloqueado.
- **A2 `canWrite = !blockedByMe`**, nunca reflete o bloqueio feito pelo outro. Ordem no envio: 404 → `409 blocked-by-me` → `409 message-not-sent` (bloqueado pelo outro ou contraparte indisponível) → `400 invalid-message`.
- **A3 Conversa vazia** só aparece na lista da contraparte quando `LastMessageAt IS NOT NULL` (quem iniciou a vê). Índices `(UserLowId, LastMessageAt DESC)` e `(UserHighId, LastMessageAt DESC)`.
- **A4 Bloquear/desbloquear** e denunciar passam pelo 404 de D3 antes de qualquer escrita; `PUT`/`DELETE /block` abrem transação e travam a conversa (`FOR NO KEY UPDATE`) antes de mexer em `UserBlocks`. Ordem de trava sempre Conversa → `ReadStates`/`UserBlocks`. Teste de corrida: bloqueio × N envios.
- **A5 Criação do par:** `INSERT ... ON CONFLICT ("UserLowId","UserHighId") DO NOTHING RETURNING "Id"` e, sem linha, `SELECT` em outro statement; `CHECK (UserLowId < UserHighId)`; Low/High por uma regra única (teste com guids que diferem só no bit alto); os dois `ConversationReadStates` no mesmo `INSERT`. Teste A→B × B→A em paralelo.
- **A6 `LastReadMessageId`** só avança (`GREATEST`); `before=` não regride; a regravação do GET também dispara quando `LastReadMessageId < novo`. Testes de `unread`.
- **A7 `IReservationParticipantLookup`** (`GetAsync(reservationId)` → `ReservationParticipantInfo(OccurrenceId, UserId, ActiveStatus?)`, XML doc "UserId nunca serializado"); Pending/Confirmed/Waitlisted valem; precedência: 404 antes de `cannot-message-self`. Substitui `IReservationOwnerLookup`. Reutilizar `GetInvitableMembersAsync` fica documentado no contrato; `memberId` do próprio chamador dá 404 (documentado). `MatchOrganizer` vale para qualquer partida existente (mesma visibilidade de `GET /matches/{id}`).
- **A8 `UserReports`:** `ConversationId` nulo e `TargetType` (para caber "partida" depois), **sem FK** para a conversa (a evidência sobrevive a ela), FKs `Restrict` para os usuários; evidência `{autor: reporter|reported, texto, createdAt}`, sem nomes nem ids, ≤ 20 mensagens, nunca devolvida nem logada; `Reason` higienizado e nunca logado. Dono provisório `Messages`, registrado no ADR. Deduplicação por janela de 24 h (índice não único `(ReporterId, ConversationId, CreatedAt)`): dentro da janela devolve 200, depois grava nova.
- **A9 Retenção da evidência:** A DEFINIR (Bruno), bloqueante para a spec de exclusão de conta e para o lançamento com usuários reais; base legal (LGPD art. 7º, VI e IX); registrado no ADR 0031, no SECURITY e no DATA. Não bloqueia esta spec.
- **A10 Notificações:** `BuildLink` com ramo `DirectMessage` (`/mensagens/{conversationId}` do payload), texto "Nova mensagem de {actor}", push genérico sem nome ("Você tem uma nova mensagem"), `NoEmailTypes`, `IsPendingDuplicate` compara `ConversationId`; o aviso só é publicado depois da checagem de bloqueio sob a trava. Testes de link, push, e-mail `Skipped`, dois avisos de conversas diferentes na mesma unidade de trabalho.
- **A11 Migration única `AddDirectMessages` na fatia 1** (schema completo); `unread` da lista sai fixo em falso até a fatia 3.
- **A12 Rate limit:** a lista usa `DmReads`; testes de 429 nas três policies e de `403 email-not-verified`.
- **A13 `RegistrationTestCleanup`:** apagar mensagens, estados, bloqueios, denúncias e conversas em que o usuário é Low **ou** High, e as `Notifications` `DirectMessage`, antes dos usuários.
- **A14 SECURITY:** a DM não aciona o gatilho "no dia em que um recurso expuser `userId`" das estatísticas; teste de JSON bruto sem `userId`, `actorUserId` nem `evidence` na lista, na conversa, no POST e na denúncia. Avisos antigos de quem foi bloqueado depois continuam no feed (risco aceito).
- **A15 Risco aceito:** abuso que continua depois da denúncia gera nova evidência só após 24 h.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Messages` + migration `AddDirectMessages` (schema completo) + contrato `IReservationParticipantLookup`: iniciar (3 alvos, idempotente, 404 uniforme, `400 cannot-message-self`), listar, ler/enviar com cursor, isolamento, validação, rate limits | R1, R2, R3, R7, R8 | Integração (Postgres real): idempotência do par, cada alvo (feliz e negado), estranho 404, envio/leitura nos dois sentidos, paginação, vazia/longa/higienização, concorrência, 401/403/429, sem `userId` na resposta | concluída — `dotnet test --filter Fecha11.Api.Tests.Messages` 14/14; `dotnet format --verify-no-changes` ok; migration `AddDirectMessages` aplicada localmente; `Order` do par testado contra a ordem do `uuid` do Postgres |
| 2 | Bloqueio/desbloqueio + denúncia: `UserBlocks`, `UserReports` com evidência, aplicação no envio e no iniciar | R4, R5, R6 | Integração: bloqueado recusado sem revelar motivo, quem bloqueou recebe `blocked-by-me`, histórico visível, desbloquear restaura, iniciar com quem bloqueou dá 404, denúncia grava evidência e é idempotente, denunciar conversa alheia 404 | concluída — `Messages` 22/22 (8 novos de bloqueio/denúncia, incluindo corrida bloqueio × envios); `dotnet format` ok |
| 3 | Aviso agregado: `ConversationReadStates`, tipo `DirectMessage` (feed/push, sem e-mail), unread da lista | R9 | Integração: um aviso por conversa até abrir, reabre, autor não é avisado, sem texto no payload, e-mail `Skipped`, atomicidade | concluída — `Messages` 27/27 (5 de aviso/não lidas); regressão Notifications+Chat 200/200; `dotnet format` ok |
| 4 | Front: `lib/messages.ts`, `/mensagens`, `/mensagens/[id]` com polling, bloquear/denunciar, pontos de entrada | R1–R9 | Vitest (lista, conversa, polling com timers falsos, bloqueio, denúncia, entradas); lint, tsc, build | concluída — Vitest 857/857 (12 novos em `tests/messages.test.tsx` + proxy), eslint e tsc limpos, `npm run build` ok |
| 5 | E2E Playwright (participante abre DM com o organizador pela partida; trocam mensagens; bloqueio impede; terceiro sem acesso) + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + ADR 0031 + gates finais | todos | E2E | concluída — E2E `direct-messages.spec.ts` 5/5; regressão E2E (match-details, notifications, friend-groups, match-chat, reservation-request/review) verde; docs e ADR 0031 (proposto) |

## Checklist de registro do módulo

`src/Fecha11.slnx`, `Api/Fecha11.Api.csproj`, `Program.cs` (usings, `AddApplicationPart`, `AddMessagesModule`, 3 policies + config), `Fecha11DbContext` (`ApplyConfigurationsFromAssembly`), `CrossModuleRelationships` (FKs), migration, `RegistrationTestCleanup` (apagar `ConversationMessages`, `ConversationReadStates`, `UserBlocks`, `UserReports`, `Conversations` do usuário antes dos usuários), `IReservationOwnerLookup` registrado por Reservations.

## Riscos e rollback

- **Superfície de abuso** maior que a do chat: mitigada por iniciar só por contexto, bloqueio, denúncia, rate limits e resposta genérica.
- **Evidência de denúncia retém texto** mesmo após exclusão de conta: premissa aceita no quiz; retenção fica registrada como obrigação a definir.
- **Enumeração de contas**: o 404 uniforme impede inferir se alguém bloqueou o chamador ou se o contexto é inválido.
- **Rollback:** reverter o código; migration aditiva (o `Down` apaga conversas, mensagens, bloqueios e denúncias).

## Gates finais

| Gate | Resultado |
|---|---|
| `dotnet test Fecha11.slnx` | 1227 passaram / 2 falharam — pré-existentes (`MatchListingTests.Item_has_all_card_fields_with_expected_values` e `Free_match_card_has_null_pricePerParticipant`, banco local com 52 ocorrências futuras) |
| `dotnet format Fecha11.slnx --verify-no-changes` | ok |
| `npx eslint .`, `npx tsc --noEmit` | limpos |
| `npx vitest run` | 857/857 |
| `npm run build` | ok (`/mensagens` e `/mensagens/[id]` geradas) |
| E2E Playwright | `direct-messages` 5/5; regressão verde (reservation-request/review falharam uma vez por login em rajada de specs e passaram isoladas 11/11) |
