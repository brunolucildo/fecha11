# 0026 — Estatísticas de jogador: derivadas na leitura, sem persistência, visíveis a qualquer usuário verificado

- **Status:** proposto (decisões de produto do Bruno, 2026-12-12: leitura por id aberta a qualquer usuário verificado, sequência por série, cada encontro conta, data cancelada não quebra a sequência; passa a `aceito` com a aprovação dele)
- **Data:** 2026-12-12

## Contexto

A spec `0022-player-statistics` pede contagens do histórico de reservas confirmadas (jogos, por categoria e nível, partidas organizadas, sequência) e a leitura das de outro usuário (R5). O único dado real é o histórico de reservas (módulo Reservations); categoria, nível, organizador, término e status vivem em Matches. Módulos só referenciam `Shared` (ADR 0003/0007/0008). Não existe perfil público e nenhuma resposta da API expõe o `userId` de terceiros.

## Decisão

1. **Derivar na leitura, sem tabela, migration, view ou job.** O cálculo roda em `PlayerStatisticsUseCase` (Reservations): uma consulta dos ids das ocorrências com reserva `Confirmed` do usuário e, por contrato, os dados de Matches em lote. A escala do MVP é pequena (premissa de `ARCHITECTURE.md`); cache ou view ficam para quando houver volume.
2. **Contratos novos em `Shared`:** `IPlayerStatisticsSource` (implementado em Matches: ocorrências jogadas, ocorrências encerradas por partida em ordem, partidas organizadas) e `IUserExistenceLookup` (implementado em Identity). `OccurrenceSummary` **não** muda.
3. **Definições:** *jogo* = reserva `Confirmed` em ocorrência com `EndsAt <= agora`, ocorrência e partida ativas; quem faltou conta (não há controle de presença). `totalPlayed`, `byCategory` e `byLevel` contam ocorrências; `organized` conta partidas do organizador, não canceladas, com ao menos uma ocorrência encerrada e não cancelada, **independente de reserva** (o organizador pode cancelar a própria). *Sequência* = maior corrida de jogos consecutivos da mesma série; uma data encerrada em que o usuário não ficou `Confirmed` quebra a corrida; data cancelada é ignorada.
4. **Visibilidade:** `GET /api/v1/users/{id}/statistics` para qualquer usuário autenticado e com e-mail verificado, só agregados (sem ids de partida/ocorrência/participante nem nomes), `Cache-Control: no-store`, rate limit `PlayerStatistics` (30/min por usuário, `RateLimiting:PlayerStatistics:PermitLimit`). Usuário inexistente (e, quando existir a anonimização, anonimizado) → `404`.

## Alternativas consideradas

- **Tabela/view materializada de contadores:** mais rápida na leitura, mas exige manter consistência com cancelamentos retroativos (o organizador pode cancelar até uma data já passada) e migration; descartada para o MVP.
- **Alterar `OccurrenceSummary` (`EndsAt`, `CompetitionLevelId`):** alargaria um DTO usado por listagem e notificações e conflitaria com a spec 0021; um contrato próprio isola o caso.
- **Só estatísticas próprias (`/me/statistics`):** mais privado; Bruno optou pela leitura por id da spec.

## Consequências

- **Privacidade:** hoje a leitura de outro usuário só é alcançável com um `userId` obtido por fora, porque a API não o expõe; no dia em que algum recurso (perfil público, chat, grupos) expuser `userId`, essa leitura passa a valer de verdade para quem o conhecer. Há risco de **inferência**: consultar os números de alguém em torno do fim de um jogo conhecido revela se a pessoa foi. Mitigado só por rate limit e por não haver horário nas respostas.
- **Cancelamento retroativo:** o organizador pode cancelar uma ocorrência já passada; o total de todos os participantes cai e a sequência pode mudar.
- **Anonimização futura:** quando a rotina de exclusão de conta existir, o usuário anonimizado deve devolver `404` em `IUserExistenceLookup` (registrado em `SECURITY.md`).
- Sem migration; rollback é reverter o código.
