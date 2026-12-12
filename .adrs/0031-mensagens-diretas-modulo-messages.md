# 0031 — Mensagens diretas: módulo Messages, início só por contexto compartilhado, trava por conversa, denúncia com evidência e aviso agregado

- **Status:** aceito (Bruno Silva, 2026-12-12)
- **Data:** 2026-12-12

## Contexto

A spec `0027-direct-messages` pede conversa 1:1 entre usuários com bloqueio e denúncia. Nenhuma resposta da API expõe o `userId` de terceiros e não há perfil público (`SECURITY.md`); `Administration` está vazio. O módulo `Chat` (ADR 0030) é o molde. Decisões do responsável (2026-12-12): iniciar conversa **só por contexto compartilhado**; criar tabela mínima `UserReports` (sem tela de moderação); aviso **agregado** como no chat.

## Decisão

1. **Módulo novo `Messages`** (`src/Modules/Messages`, só referencia `Shared`): `Conversations` (par ordenado `UserLowId < UserHighId`, `CHECK` e índice único), `ConversationMessages` (`Id` `bigint` como cursor, `Text` nulo = removida), `ConversationReadStates`, `UserBlocks`, `UserReports`. FKs só no host: `Restrict` para `AspNetUsers`; mensagens e estados em `Cascade` para a conversa; `UserReports` **sem** FK para a conversa (a evidência sobrevive). Migration aditiva `AddDirectMessages`.
2. **Início só por contexto compartilhado**, com destinatário sempre por id opaco (nunca `userId`): organizador da partida (`matchId`), membro confirmado de grupo em que o chamador também é confirmado (`groupId` + `memberId`) e participante da partida do próprio organizador (`matchId` + `reservationId`, via `IReservationParticipantLookup`). Falhas dão o mesmo `404 target-not-found`; criação idempotente por `INSERT … ON CONFLICT DO NOTHING`. Isto **não** abre exposição de `userId` nem perfil público.
3. **Ordem do par:** igual à do `uuid` do Postgres (ordinal do hex), não a de `Guid.CompareTo`.
4. **Trava por conversa** (`FOR NO KEY UPDATE`) em envio e bloqueio: serializa a ordem do `Id` e torna exatos bloqueio e destinatário. O bloqueio é por quem bloqueia; a outra pessoa nunca descobre (`409 message-not-sent` genérico; quem bloqueou recebe `blocked-by-me`).
5. **Denúncia com evidência:** `UserReports` guarda o motivo (≤ 500) e um JSON com as últimas ≤ 20 mensagens (autor "reporter"/"reported", texto, data; sem nomes nem ids), com janela de 24 h contra duplicidade. Sem tela de moderação nesta spec.
6. **Aviso agregado** igual ao do chat (um por conversa até abrir; feed e push, sem e-mail, sem texto); tela com polling de ~10 s por cursor, pausa com a aba oculta.
7. **LGPD:** a futura exclusão de conta deve gravar `Text = NULL` nas mensagens do titular e apagar `ConversationReadStates` e `UserBlocks`; a evidência de denúncia é retida (prazo **A DEFINIR** pelo responsável, bloqueante para a spec de exclusão de conta e para o lançamento com usuários reais).

## Alternativas consideradas

- **Iniciar por qualquer usuário / perfil público:** exigiria expor `userId` e criar perfil; descartado.
- **Denúncia só como registro de log:** sem evidência nem retenção controlada; descartado.
- **Cursor por `CreatedAt`, WebSocket, aviso por mensagem:** pelos mesmos motivos do ADR 0030.
- **Sem trava de conversa:** bloqueio e envio concorrentes poderiam furar o bloqueio.

## Consequências

- `UserReports` fica provisoriamente no módulo `Messages` até existir moderação (`Administration`).
- Mensagem apagada vira `Text = NULL`; sem purga nesta spec.
- O GET tem efeito colateral idempotente restrito ao estado do chamador.
- Rollback: reverter o código; a migration é aditiva (o `Down` apaga as tabelas). Aplicar `AddDirectMessages` em produção **antes** do deploy.
