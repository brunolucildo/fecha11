# Plano — Chat de grupo por ocorrência

- **Status:** rascunho (aguardando validação do Advisor)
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

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Chat` + migration `AddChat`: acesso (organizador OU `Confirmed`, 404 uniforme), `POST`/`GET` com cursor, higienização, ciclo de vida (`canWrite`, `409 chat-closed`), rate limit | R1, R2, R3, R4, R5, R6, R9 | Integração (Postgres real): envio/leitura entre dois membros, isolamento por ocorrência e `matchId` divergente, `Pending`/`Waitlisted`/estranho 404, entrada imediata ao confirmar, saída ao cancelar/remover com histórico preservado, organizador mantém acesso ao cancelar a própria reserva, mensagem vazia/longa/higienização, paginação (`after`/`before`), cancelada e encerrada só leitura, sem `userId` na resposta, 401/403/429, mensagem removida (texto nulo) | pendente |
| 2 | Aviso agregado: `ChatReadStates`, notificação `MatchChatMessages` (feed/push, sem e-mail), zerar ao abrir | R1 (aviso) | Integração: um aviso por membro até abrir, reabre depois de abrir, autor não é avisado, não membro nunca, atomicidade com a mensagem, concorrência de envios, textos de feed/push e e-mail pulado | pendente |
| 3 | Front: `lib/chat.ts`, `MatchChat` na tela de detalhes (carregando, vazio, enviar, falha mantém texto, polling 10 s, só leitura) | R1–R6, R9 | Vitest (componente e polling com timers falsos); lint, tsc, build | pendente |
| 4 | E2E Playwright (organizador e participante confirmado trocam mensagens; estranho não vê o chat; cancelar a reserva remove o acesso; organizador mantém) + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + ADR 0030 + gates finais | todos | E2E | pendente |

## Checklist de registro do módulo

`src/Fecha11.slnx` (pasta `/Modules/Chat/`), `Api/Fecha11.Api.csproj`, `Program.cs` (`using`, `AddApplicationPart`, `AddChatModule()`, política `ChatMessages`, config `RateLimiting:ChatMessages:PermitLimit`), `Fecha11DbContext` (`ApplyConfigurationsFromAssembly`), `CrossModuleRelationships` (FKs), migration `AddChat`, `RegistrationTestCleanup` (apagar mensagens e estados do usuário antes dele).

## Riscos e rollback

Vazamento de acesso (autorização por requisição, 404 uniforme, testes de borda); enumeração de ocorrências (mesmo 404); spam (rate limit 20/min); polling em massa (cursor, pausa com aba oculta, intervalo de 10 s; sem websocket nesta spec); texto livre com dado pessoal (apagável pela obrigação D9, nunca em log); notificação agregada não avisa quem não abre o chat nem depois de ler só o aviso (aceito). Migration aditiva; rollback preferido: reverter o código e manter as tabelas; o `Down` apaga as mensagens reais, só com confirmação explícita.
