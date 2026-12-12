# 0027 — Emblemas: módulo Achievements, concessão ao abrir o perfil (GET idempotente) e emblema permanente

- **Status:** aceito (Bruno Silva, 2026-12-12)
- **Data:** 2026-12-12

## Contexto

A spec `0023-achievement-badges` pede um catálogo de emblemas ligados às estatísticas da spec 0022 (jogos, partidas organizadas, sequência), visível só ao próprio usuário, com notificação (R5) quando um emblema é conquistado. Módulos só referenciam `Shared` (ADR 0003/0007/0008); usuários são anonimizados, nunca apagados.

## Decisão

1. **Módulo novo `Achievements`** com a tabela `UserBadges(Id, UserId, BadgeId, UnlockedAt)` e índice único não parcial `UX_UserBadges_UserId_BadgeId`. O catálogo (8 emblemas, critério `métrica >= limite`) vive em código; só o desbloqueio é persistido. FK `UserId → AspNetUsers` declarada no host, `Restrict`.
2. **Leitura de estatísticas por contrato:** `IPlayerStatisticsReader` (`Shared/Contracts/Reservations`, implementado em Reservations sobre o `PlayerStatisticsUseCase` da spec 0022). Nenhum módulo novo referencia outro.
3. **Concessão ao abrir o perfil, sem job nem evento** (decisão do responsável, 2026-12-12): `GET /api/v1/me/badges` avalia e concede o que falta, e devolve o catálogo inteiro (bloqueados visíveis). O GET tem efeito colateral idempotente; resposta com `Cache-Control: no-store`.
4. **Concorrência:** cada concessão é `INSERT … ON CONFLICT ("UserId","BadgeId") DO NOTHING` dentro de uma transação explícita; só quem inseriu é considerado "novo" (e, na fatia 2, só ele publica a notificação). Chamadas paralelas nunca duplicam.
5. **Permanência:** emblema desbloqueado nunca é revogado (cancelamento retroativo e mudança de limite não o removem).
6. **Privacidade:** só os emblemas do próprio usuário; sem perfil público nem leitura por id.
7. **Notificação** `BadgeUnlocked` (fatia 2): uma notificação agregada por avaliação; guarda só `badgeId`/`badgeCount`, o nome é resolvido na leitura por `IBadgeCatalogLookup` (`Shared/Contracts/Achievements`).

## Alternativas consideradas

- **Job/evento ao encerrar o jogo:** concessão imediata e sem efeito em GET, mas exige agendador e ligação entre módulos; descartada pelo responsável (só ao abrir o perfil).
- **`POST /me/badges/evaluate` separado:** semântica de verbo mais limpa, mas o front teria de chamar duas rotas a cada abertura; mantido o GET idempotente.
- **Catálogo em tabela:** permitiria edição por UI, fora do escopo; em código evita migration a cada emblema.

## Consequências

- Quem nunca abre o perfil não recebe emblema nem notificação.
- A avaliação roda a agregação da spec 0022 a cada abertura (rate limit `Badges`, 30/min por usuário, `RateLimiting:Badges:PermitLimit`).
- **LGPD:** a futura rotina de anonimização/exclusão de conta deve apagar os `UserBadges` do titular (registrado em `DATA.md` e `SECURITY.md`).
- Migration `AddUserBadges` precisa ser aplicada em produção antes do deploy; rollback = reverter o código e (se desejado) a migration.
