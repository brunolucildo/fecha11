# Plano — Chat de grupo por ocorrência

- **Status:** concluído (PR #37 mesclado; ADR 0030 aceito)
- **Slug:** match-group-chat
- **Spec:** `.specs/0026-match-group-chat.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0026-match-group-chat` (a partir da `main` em `ff7e9f2`, com 0025 mesclada)
- **Iteração:** `não` (política do projeto), sobreposta por "Segue sem interrupções" (Bruno, 2026-12-12): seguir as fatias sem pausar; parar só em pendência bloqueante, gate falhando ou premissa mudada. PR só quando pedido; nunca merge.

## Contexto

Chat de texto por ocorrência: organizador e participantes com reserva `Confirmed`. O acesso é calculado a cada requisição a partir do estado real da reserva (`IReservationStatusLookup`) mais a identidade de organizador (R9, `IOccurrenceSummaryLookup`), nunca por lista própria de membros (spec §8). Módulos só referenciam `Shared`. Não há websocket (premissa da spec); a tela atualiza por polling.

## Decisões de Bruno (quiz de 2026-12-12)

- **Ciclo de vida:** envio enquanto a ocorrência está ativa (ocorrência e partida `Active`) e `agora < EndsAt`; depois, ou se cancelada, só leitura (o histórico segue legível a quem ainda tem acesso).
- **Atualização:** a tela atualiza sozinha a cada ~10 s com o chat aberto (polling leve só de mensagens novas, por cursor); sem websocket.
- **Avisos:** **aviso agregado**: uma notificação "Novas mensagens em {partida}" por membro até ele abrir o chat; exige estado de leitura e tipo novo.
- **Autor e LGPD:** o chat mostra o nome de exibição (ex. "Rafa M."); na futura anonimização/exclusão de conta o autor vira "Participante" e o **texto é apagado** ("mensagem removida").
- Premissas da spec mantidas: limite de 2000 caracteres; só texto; sem denúncia/moderação; sem expurgo.

## Requisitos

R1–R9 da spec. Mapeamento: R1/R2 → `POST`/`GET` do chat; R3/R9 → autorização por requisição (organizador OU `Confirmed`; demais `404`); R4/R5 → consequência direta do cálculo por requisição (sem lista de membros); R6 → validação 1–2000 após higienização.

## Decisões técnicas (a validar pelo Advisor)

- **D1 — Módulo novo `Chat`** (12º; só `Shared`; template: Groups). Tabelas `ChatMessages(Id bigint identity, OccurrenceId, AuthorId, Text varchar(2000) NULL, CreatedAt)` (`Text` nulo = mensagem removida; índice `(OccurrenceId, Id)`) e `ChatReadStates(OccurrenceId, UserId, NoticePending bool, UpdatedAt)` (PK composta). FKs só no host (`CrossModuleRelationships`): `OccurrenceId → MatchOccurrences` `Cascade`; `AuthorId`/`UserId → AspNetUsers` `Restrict`. Migration `AddChat` aditiva. O `Id` identity é o cursor de paginação/polling.
- **D2 — Acesso (R3/R9, spec §7.2):** `IOccurrenceSummaryLookup.GetAsync([occurrenceId])` fornece `MatchId`, `OrganizerId`, status e `EndsAt`; `matchId` da rota precisa casar com o `MatchId` da ocorrência. Acesso = `userId == OrganizerId` **ou** `IReservationStatusLookup.GetMyReservationAsync(...).ActiveStatus == Confirmed`. Ocorrência inexistente, `matchId` divergente, sem acesso (inclui `Pending`/`Waitlisted`): o mesmo `404 chat-not-found`.
- **D3 — Endpoints** (rewrite `/api/v1/matches/:path*` já existe): `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/chat?after={id}&before={id}&limit=` → `{ items: [{ id, authorName, isMine, text, createdAt }], canWrite, hasMore }`. Sem `after`/`before`: as últimas 50 em ordem crescente; `after`: até 100 mais novas; `before`: até 50 anteriores. `removed` = texto nulo ("mensagem removida"). `POST` mesma rota `{ text }` → `201` com o item; `400 invalid-message`; `409 chat-closed` (ocorrência cancelada, partida cancelada ou `agora >= EndsAt`); `429` (política `ChatMessages`, `RateLimiting:ChatMessages:PermitLimit`, padrão 20/min por usuário). Nunca `userId` do autor (só `authorName` e `isMine`).
- **D4 — Conteúdo (R6):** higienização antes do limite (como reviews): remove caracteres de formato Unicode e controles (mantém `\n`), colapsa 3+ quebras, `trim`; vazio ou > 2000 → `400`. Texto nunca em log nem em payload de notificação. React escapa na renderização.
- **D5 — Aviso agregado:** `ChatReadStates.NoticePending`. No envio, na mesma transação da mensagem: destinatários = organizador + `Confirmed` (via `IOccurrenceRecipientsLookup`) menos o autor; `INSERT … ON CONFLICT DO NOTHING` das linhas faltantes e `UPDATE … SET NoticePending = true WHERE NoticePending = false … RETURNING UserId`; só quem voltou do `UPDATE` recebe a notificação `MatchChatMessages` (`INotificationPublisher`, ator nulo, `DedupeKey` nulo). Qualquer `GET` do chat (abrir ou polling) zera `NoticePending` do chamador (`UPDATE` condicional, 0 linhas quase sempre). Assim: um aviso por membro até ele abrir o chat; quem sai do chat deixa de receber (acesso recalculado) e linhas órfãs são inofensivas.
- **D6 — Notificação `MatchChatMessages`:** tipo novo; `IsKnownType`; link `/matches/{id}?occurrenceId={occ}#chat`; texto de feed "Novas mensagens em {partida}"; push "Novas mensagens" com só nome/data da partida (regra de tela bloqueada, nunca nomes ou texto); **sem template de e-mail** (o job marca `Skipped`), para um chat ativo não virar spam de e-mail.
- **D7 — Rate limit e custo do polling:** política `ChatMessages` só no `POST`; o `GET` não tem limite próprio (autorização + paginação por cursor; ~6 req/min por tela aberta; polling pausa com a aba oculta).
- **D8 — Front:** componente `MatchChat` montado em `match-details-view.tsx` quando `isOrganizer || myReservationStatus === "Confirmed"`; carregando, vazio ("nenhuma mensagem ainda, comece a conversa"), erro de envio mantém o texto no campo, `canWrite=false` mostra "Chat encerrado" sem o campo; polling por cursor a cada 10 s (pausa em `document.hidden`, retoma ao voltar), para em 401/403/404 repetidos.
- **D9 — LGPD:** `Text` é dado pessoal potencial digitado pelo titular. Obrigação da futura anonimização/exclusão de conta: `Text = NULL` nas mensagens do titular (autor aparece como "Participante"); FK `Restrict` bloqueia apagar o usuário enquanto houver linhas; apagar também os `ChatReadStates` do titular. Registrar em `DATA.md`/`SECURITY.md` a distinção da spec §9 (dado digitado voluntariamente vs. PII de perfil).
- **D10 — ADR 0030:** novo módulo, acesso derivado da reserva, polling por cursor, aviso agregado com estado de leitura próprio, mensagens removíveis (texto nulo).

## Ajustes do Advisor (reconciliam D1–D10; prevalecem sobre o texto acima)

- **A1/A2 — Trava por ocorrência no `POST` e ordem do cursor:** o envio abre transação e chama `IOccurrenceSeatGate.LockOccurrenceAsync(matchId, occurrenceId)` **antes** do INSERT (retorna `null` para ocorrência inexistente ou `matchId` divergente → `404 chat-not-found`). Serializa os envios da ocorrência (o `Id` identity passa a seguir a ordem de confirmação dentro dela, então o polling por `after` nunca perde mensagem) e dá acesso, `canWrite` e destinatários exatos contra cancelar/remover/aprovar/cancelar ocorrência (mesma trava, ADR 0014). Depois da trava, `EndsAt`/status vêm de `IOccurrenceSummaryLookup`. Atualizar o comentário do contrato (hoje só Reservations o consome) e registrar na ADR 0030.
- **A3 — Aviso não vira spam para quem está com o chat aberto:** `ChatReadStates.LastSeenAt`. O `GET` grava só se o valor tem mais de ~20 s; o envio marca `NoticePending` só para quem não abriu o chat nos últimos ~30 s (`LastSeenAt IS NULL OR LastSeenAt < agora - 30 s`). Continua fiel a "um aviso até ele abrir o chat".
- **A4 — SQL do aviso:** `Distinct` e ordenar os `UserId` (organizador costuma ter reserva `Confirmed`); no mesmo envio zerar `NoticePending` de quem tem estado mas deixou de ser destinatário (quem sai e volta volta a ser avisado). Com a trava (A1) não há deadlock.
- **A5 — Sem e-mail de verdade:** conjunto de tipos "sem e-mail" no módulo Notifications; o publisher cria a linha já com `EmailStatus = Skipped` (fora do índice do outbox), sem ocupar o lote do job. Teste confere o status logo depois do `POST`.
- **A6 — Notificação:** `IsKnownType`, `#chat` em `BuildLink`, texto de feed e push (só nome e data da partida); no front, tratar `#chat` como `#pedidos` (rolar depois que o chat montar).
- **A7 — `GET`:** política própria `ChatReads` (`RateLimiting:ChatReads:PermitLimit`, padrão 60/min por usuário) e `Cache-Control: no-store`; sem itens novos, pular a busca de nomes. O efeito colateral do `GET` é mínimo (só zera aviso e atualiza `LastSeenAt`).
- **A8 — Higienização própria do Chat** (sem referenciar Reviews): normaliza `\r\n`, mantém só `\n`, remove formato Unicode e controles, colapsa 3+ quebras, `trim`, mede `string.Length`. Ordem das validações: acesso (404) → `409 chat-closed` → conteúdo (`400`). `after` e `before` juntos → `400`; `limit` normalizado (padrão 50, máx 100).
- **A9 — 404 uniforme:** teste compara o ProblemDetails inteiro entre inexistente, `matchId` divergente e sem acesso; texto nunca em log, erro ou payload.
- **A10 — Ciclo de vida:** `canWrite` = partida e ocorrência ativas e `agora < EndsAt` (`TimeProvider`). Cancelar a ocorrência não muda as reservas: `Confirmed` mantém leitura.
- **A11 — Front:** no primeiro `404` o polling para e mostra "Você não participa mais deste chat"; 401/403 usam limite de falhas consecutivas (como `lib/notifications.ts`); repetir a busca enquanto `hasMore`.
- **A12 — LGPD:** autor anonimizado aparece como "Participante" pelo fallback `null` de `IUserDisplayNameLookup`; `RegistrationTestCleanup` apaga `ChatMessages` e `ChatReadStates` antes do usuário; retenção sem expurgo segue como dívida.
- **A13–A15:** o módulo Chat só usa `Shared` (resumo da ocorrência, reserva, destinatários, nomes, `IOccurrenceSeatGate`, `INotificationPublisher`); testes extras: duas mensagens concorrentes + polling, cancelar × enviar, supressão do aviso com o chat aberto, quem sai e volta, e-mail `Skipped` na criação; E2E espera até ~15 s pelo ciclo ou recarrega. Atualizar `ARCHITECTURE.md` (regra por tipo no Notifications) e `SECURITY.md` (distinção da spec §9, `GET` com efeito colateral).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Chat` + migration `AddChat`: acesso (organizador OU `Confirmed`, 404 uniforme), `POST`/`GET` com cursor, higienização, ciclo de vida (`canWrite`, `409 chat-closed`), rate limit | R1, R2, R3, R4, R5, R6, R9 | Integração (Postgres real): envio/leitura entre dois membros, isolamento por ocorrência e `matchId` divergente, `Pending`/`Waitlisted`/estranho 404, entrada imediata ao confirmar, saída ao cancelar/remover com histórico preservado, organizador mantém acesso ao cancelar a própria reserva, mensagem vazia/longa/higienização, paginação (`after`/`before`), cancelada e encerrada só leitura, sem `userId` na resposta, 401/403/429, mensagem removida (texto nulo) | concluída — `dotnet test --filter Fecha11.Api.Tests.Chat` 15/15; `dotnet format --verify-no-changes` ok; migration `AddChat` aplicada localmente |
| 2 | Aviso agregado: `ChatReadStates`, notificação `MatchChatMessages` (feed/push, sem e-mail), zerar ao abrir | R1 (aviso) | Integração: um aviso por membro até abrir, reabre depois de abrir, autor não é avisado, não membro nunca, atomicidade com a mensagem, concorrência de envios, textos de feed/push e e-mail pulado | concluída — `dotnet test --filter Fecha11.Api.Tests.Chat` 20/20 (5 de aviso); regressão Notifications+Reservations 406/406 |
| 3 | Front: `lib/chat.ts`, `MatchChat` na tela de detalhes (carregando, vazio, enviar, falha mantém texto, polling 10 s, só leitura) | R1–R6, R9 | Vitest (componente e polling com timers falsos); lint, tsc, build | concluída — Vitest 844/844 (12 novos em `match-chat.test.tsx`); eslint, tsc e `npm run build` ok. Ajuste: GETs do chat excluídos do helper `detailsCalls` e erro de carga do chat usa `role="status"` |
| 4 | E2E Playwright (organizador e participante confirmado trocam mensagens; estranho não vê o chat; cancelar a reserva remove o acesso; organizador mantém) + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + ADR 0030 + gates finais | todos | E2E | concluída — E2E `match-chat.spec.ts` 5/5; docs e ADR 0030 (proposto) |

## Checklist de registro do módulo

`src/Fecha11.slnx` (pasta `/Modules/Chat/`), `Api/Fecha11.Api.csproj`, `Program.cs` (`using`, `AddApplicationPart`, `AddChatModule()`, política `ChatMessages`, config `RateLimiting:ChatMessages:PermitLimit`), `Fecha11DbContext` (`ApplyConfigurationsFromAssembly`), `CrossModuleRelationships` (FKs), migration `AddChat`, `RegistrationTestCleanup` (apagar mensagens e estados do usuário antes dele).

## Riscos e rollback

Vazamento de acesso (autorização por requisição, 404 uniforme, testes de borda); enumeração de ocorrências (mesmo 404); spam (rate limit 20/min); polling em massa (cursor, pausa com aba oculta, intervalo de 10 s; sem websocket nesta spec); texto livre com dado pessoal (apagável pela obrigação D9, nunca em log); notificação agregada não avisa quem não abre o chat nem depois de ler só o aviso (aceito). Migration aditiva; rollback preferido: reverter o código e manter as tabelas; o `Down` apaga as mensagens reais, só com confirmação explícita.


## Gates finais

- `dotnet test Fecha11.slnx`: 1200 passaram, 2 falharam (pré-existentes: `MatchListingTests.Item_has_all_card_fields_with_expected_values` e `Free_match_card_has_null_pricePerParticipant`, banco local com 52 ocorrências futuras).
- `dotnet format --verify-no-changes` ok; Vitest 844/844; eslint, tsc e `npm run build` ok.
- E2E: `match-chat` 5/5; regressão `match-details`, `reservation-request`, `notifications`, `friend-groups-match` ok (um flake de partida a frio na primeira execução de `reservation-request`, verde isolado 6/6).
