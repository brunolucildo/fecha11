# API — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (convenções); o `OpenAPI`/Swagger publicado pelo back-end, quando existir, é a fonte de verdade do contrato real.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Espaço de URLs e versionamento

- REST, versionado por URL: `/api/v1/...` (sugestão aprovada, rodada de fechamento de arquitetura).
- Rotas em inglês, kebab-case. Exemplos:
  - `GET /api/v1/matches` — descoberta/listagem com filtros.
  - `GET /api/v1/matches/{id}` — detalhes da partida.
  - `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations` — solicitar reserva.
  - `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/{reservationId}` — aprovar/rejeitar/cancelar.
  - `GET /api/v1/me/reservations` — minhas participações.
  - `GET /api/v1/me/matches` — minhas partidas organizadas.

## Autenticação

- ASP.NET Core Identity, com cookie/token de sessão (⚠ A DEFINIR: cookie de sessão vs. JWT Bearer — impacto: afeta o front-end Next.js e o armazenamento do token — dono: Bruno, a decidir na spec de fundação da autenticação).
- Toda rota, exceto registro/login/recuperação de senha/verificação de e-mail, exige usuário autenticado e com e-mail verificado.

## Formato de erro

**Problem Details (RFC 7807)** (sugestão aprovada). Exemplo de forma:

```json
{
  "type": "https://fecha11.app/errors/capacity-exceeded",
  "title": "A ocorrência já atingiu a capacidade máxima",
  "status": 409,
  "detail": "Não é possível confirmar a reserva: 0 vagas disponíveis."
}
```

## Paginação

- ⚠ A DEFINIR: cursor-based vs. offset/limit para a listagem de partidas — impacto: afeta a spec de descoberta/listagem — dono: Bruno, a decidir quando essa spec for escrita (recomendação a apresentar nessa hora: offset/limit é suficiente para a escala pequena do MVP).

## Idempotência

- Solicitar reserva duas vezes para a mesma ocorrência não cria duas reservas (regra de negócio, `BUSINESS.md`); a segunda chamada retorna a reserva existente ou um erro claro, nunca um estado inconsistente.
- Aprovação/rejeição de reserva é idempotente: aplicar a mesma transição duas vezes não altera o estado além da primeira aplicação nem gera erro de concorrência vazando para o usuário.

## Rate limit

- Endpoints sensíveis (login, recuperação de senha, verificação de e-mail, criação de reserva) têm rate limit (decidido em princípio, `SECURITY.md`); ⚠ A DEFINIR: limites numéricos exatos — impacto: baixo, ajustável sem quebrar contrato — dono: Bruno, a decidir na spec de autenticação.

## Contrato de eventos/webhooks

Não há webhooks expostos a terceiros no MVP. Eventos de domínio internos (ex.: `ReservaConfirmada`, `VagaLiberada`) circulam só dentro do monólito, entre módulos, via contratos públicos (ver `ARCHITECTURE.md`) — não são expostos como API pública.

## Documentação publicada

OpenAPI/Swagger será publicado pelo próprio back-end ASP.NET Core quando o projeto existir; este documento registra as convenções que o Swagger deve refletir, não o substitui.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| REST, `/api/v1`, Problem Details, kebab-case em inglês | sugestão aprovada | Rodada de fechamento de arquitetura, 2026-12-04 | Contrato de toda a API | — |
| Esquema de sessão (cookie vs. JWT) | A DEFINIR | Não decidido | Afeta front-end e armazenamento de token | Bruno |
| Estratégia de paginação | A DEFINIR | Não decidido | Afeta a spec de descoberta | Bruno |
| Limites numéricos de rate limit | A DEFINIR | Não decidido, não bloqueante | Baixo | Bruno |
