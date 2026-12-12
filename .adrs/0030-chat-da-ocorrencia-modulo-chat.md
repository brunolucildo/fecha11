# 0030 — Chat da ocorrência: módulo Chat, trava por ocorrência, polling por cursor e aviso agregado

- **Status:** aceito (Bruno Silva, 2026-12-12)
- **Data:** 2026-12-12

## Contexto

A spec `0026-match-group-chat` pede uma conversa por ocorrência entre o organizador e os participantes confirmados. Até aqui não havia texto livre entre usuários, nem tabela de mensagens. Módulos só referenciam `Shared` (ADR 0003/0008), toda escrita de reserva toma antes a trava da ocorrência (ADR 0014) e as notificações entram na mesma transação do evento de negócio (ADR 0019). O responsável decidiu (2026-12-12): escrever até `EndsAt` e depois só leitura; atualização automática a cada ~10 s sem websocket; aviso **agregado** de mensagens novas; nome de exibição do autor e, na futura exclusão de conta, autor "Participante" e **texto apagado**.

## Decisão

1. **Módulo novo `Chat`** (`src/Modules/Chat`, só referencia `Shared`): tabelas `ChatMessages` (`Id` `bigint` identity como cursor, `Text` nulo = mensagem removida) e `ChatReadStates` (`(OccurrenceId, UserId)`, `NoticePending`, `LastSeenAt`). FKs só no host: `Cascade` para a ocorrência, `Restrict` para `AspNetUsers`. Migration aditiva `AddChat`.
2. **Acesso a cada requisição:** organizador **ou** reserva `Confirmed` (via `IOccurrenceSummaryLookup` e `IReservationStatusLookup`). Ocorrência inexistente, `matchId` divergente e sem acesso (inclusive `Pending`/`Waitlisted`) dão o **mesmo** `404 chat-not-found`.
3. **Trava por ocorrência no envio** (`IOccurrenceSeatGate.LockOccurrenceAsync`, a mesma das reservas): serializa os envios (a ordem do `Id` é a ordem de commit, base do cursor), torna exatos o acesso, o `canWrite` e a lista de destinatários, e reconfere o acesso sob a trava. Ordem de validação: 404, `409 chat-closed` (cancelada ou `now >= EndsAt`), `400 invalid-message`.
4. **Polling por cursor, sem websocket:** `GET ...?after=` a cada ~10 s no front (pausa com a aba oculta; para no primeiro 404), `before=` para histórico; `Cache-Control: no-store`; rate limit próprio (`ChatReads` 60/min, `ChatMessages` 20/min).
5. **Aviso agregado:** na mesma transação do envio, os destinatários (organizador e confirmados, menos o autor) passam de "sem aviso" a "avisado" por um `UPDATE` condicional atômico que devolve só quem mudou; só esses recebem `MatchChatMessages`. Abrir o chat (GET) zera o aviso; `LastSeenAt` (regravado só quando velho, ~20 s) evita avisar quem está com a tela aberta (janela de 30 s). Quem deixou de ser destinatário tem o aviso pendente zerado.
6. **Notificação sem e-mail:** `MatchChatMessages` é só feed e push; o publisher cria a linha com `EmailStatus = Skipped` (conjunto de tipos sem e-mail). Não carrega texto nem autor; o push mostra só nome e data da partida; link `...#chat`.
7. **Texto:** higienizado no servidor (módulo próprio, sem depender de Reviews), 1–2000 caracteres, sem HTML interpretado.
8. **LGPD:** a futura anonimização do titular deve gravar `Text = NULL` nas mensagens dele e apagar os `ChatReadStates`; a FK `Restrict` impede apagar o usuário antes disso.

## Alternativas consideradas

- **WebSocket/SignalR:** tempo real, mas infraestrutura nova (conexões longas no free tier); descartado por Bruno.
- **Um aviso por mensagem:** ruidoso e custoso; descartado pelo aviso agregado.
- **Aviso por e-mail:** fora do escopo; o feed e o push bastam.
- **Cursor por `CreatedAt`:** empata e não segue a ordem de commit; o `Id` identity sob trava é estável.
- **Sem trava de ocorrência:** destinatários e `canWrite` poderiam ficar defasados e a ordem do `Id` divergir da de commit.

## Consequências

- Mensagem apagada vira `Text = NULL` (o histórico mantém a linha); sem purga nesta spec.
- Quem perde a reserva perde o chat imediatamente; o organizador mantém o histórico.
- Sem denúncia nem moderação (risco aceito pelo responsável).
- O GET tem efeito colateral idempotente e restrito ao estado do próprio chamador.
- Rollback: reverter o código; a migration é aditiva (o `Down` apaga as mensagens).
