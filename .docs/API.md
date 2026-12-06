# API — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (convenções); o `OpenAPI`/Swagger publicado pelo back-end, quando existir, é a fonte de verdade do contrato real.
> **Status:** parcialmente implementado — autenticação e recuperação/troca de senha (specs `0003-login-session-protected-routes`, `0004-password-recovery-change`) já existem de verdade; o restante das rotas abaixo continua sendo o alvo.
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de autenticação atualizada em 2026-12-06 após a implementação das specs 0003 e 0004)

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

**Decidido e implementado (spec 0003, ADR 0009):** JWT Bearer de acesso (HS256, 15 min, guardado só em memória no front, nunca em `localStorage`/cookie legível por JavaScript) + refresh token opaco rotativo (30 dias absolutos por família) entregue via cookie `httpOnly`, `SameSite=Lax`, `Secure` fora de `Development`, nome `fecha11_refresh`. Toda rota, exceto registro/login/confirmação de e-mail/reenvio de verificação/`refresh`/recuperação de senha, exige usuário autenticado e com e-mail verificado (policy `EmailVerified`).

**Front-end e back-end como mesma origem para as rotas de sessão:** o front (Next.js) reescreve `/api/v1/auth/:path*` para o back via `rewrites()` (`next.config.ts`, variável server-only `API_ORIGIN`) — o navegador nunca vê essas chamadas como cross-site, o que evita a restrição de cookie de terceiro do Safari/iOS e dispensa CORS/CSRF dedicados para elas. Isso cobre `login`/`refresh`/`logout`/`me`/`change-password` (todas dependem do cookie ou do Bearer de uma sessão já aberta). `register`/`confirm-email`/`resend-verification`/`forgot-password`/`reset-password` (specs 0002/0004) continuam chamando o back diretamente (`NEXT_PUBLIC_API_URL`), sem cookie envolvido — são anônimos por natureza (quem usa não tem sessão ainda).

### Endpoints de sessão

Todos sob `/api/v1/auth/`, Problem Details no erro.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/login` | `{ email, password }` | `200` `{ accessToken, accessTokenExpiresAt, user: { id, email } }` + `Set-Cookie` do refresh token | `401` genérico (credenciais erradas, conta inexistente ou bloqueada — não diferenciável); `403` "email-not-verified" (senha certa, conta não verificada); `429` rate limit |
| `POST /api/v1/auth/refresh` | (lê o cookie) | `200` igual ao login + `Set-Cookie` rotacionado | `401` genérico (cookie ausente/inválido/expirado, ou reuso de token já revogado fora da janela de 30s — revoga a família inteira) |
| `POST /api/v1/auth/logout` | (lê o cookie, se existir) | `200` sempre (idempotente), revoga só o token apresentado, limpa o cookie | — |
| `GET /api/v1/auth/me` | `Authorization: Bearer <access token>` | `200` `{ id, email }` | `401` Problem Details real (`application/problem+json`), sem token ou token inválido/expirado |

### Endpoints de recuperação/troca de senha (spec 0004, ADR 0009 item 8)

Anônimos (`forgot-password`/`reset-password`) ou autenticados (`change-password`), mesma `AuthController`, Problem Details no erro.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/forgot-password` | `{ email }` | `202 Accepted` sempre, independente de o e-mail existir ou de a conta estar verificada (resposta e tempo de resposta idênticos — nunca revela o estado da conta) | — |
| `POST /api/v1/auth/reset-password` | `{ userId, token, newPassword, newPasswordConfirmation }` | `200 OK` sem corpo — também confirma o e-mail e limpa o lockout da conta; revoga **todas** as famílias de refresh token do usuário | `400` Problem Details `invalid-or-expired-reset-link` (token inválido/expirado/já usado, ou `userId` que não corresponde a ninguém — mesmo branch, nunca diferenciado); `400` `ValidationProblemDetails` (nova senha não atende à política, ou confirmação não bate — o token **não** é consumido nesse caso, continua válido para nova tentativa) |
| `POST /api/v1/auth/change-password` | `{ currentPassword, newPassword, newPasswordConfirmation }` (autenticado, `Authorization: Bearer` + cookie `fecha11_refresh`) | `200 OK` sem corpo — revoga todas as famílias de refresh token do usuário **exceto** a da sessão que fez a troca (resolvida pelo cookie apresentado) | `400` Problem Details `incorrect-current-password` (senha atual errada, inclusive se a conta já estiver bloqueada por tentativas anteriores — mesmo lockout de `login`); `400` `ValidationProblemDetails` (nova senha não atende à política); `401` se não autenticado |

A revogação em massa de `reset-password`/`change-password` reaproveita o mecanismo de rotação de refresh token do ADR 0009 (item 5) em vez de duplicá-lo — ver ADR 0009, item 8, para o desenho completo (inclusive a condição de corrida que o desenho precisa evitar).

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

- **Decidido e implementado (spec 0003):** duas policies de rate limit (`RateLimiterPolicyNames`), configuráveis via `appsettings` (`RateLimiting:AuthEndpoints:PermitLimit`, `RateLimiting:SessionMaintenance:PermitLimit`), com `appsettings.Development.json` sobrescrevendo para valores mais altos (ajustáveis sem redeploy de código):
  - `AuthEndpoints` (sensível a força bruta): `register`, `login`, `confirm-email`, `resend-verification`, `forgot-password`, `reset-password`, `change-password` (spec 0004 — os 3 novos ficam nessa policy, não na `SessionMaintenance`, porque todos verificam ou trocam uma credencial).
  - `SessionMaintenance` (mais generosa, para não penalizar um recarregamento legítimo da página): `refresh`, `logout`, `me`.
- Criação de reserva (fora do escopo das specs 0002/0003) ainda não tem rate limit implementado; ⚠ A DEFINIR quando a spec de reservas for escrita.

## Contrato de eventos/webhooks

Não há webhooks expostos a terceiros no MVP. Eventos de domínio internos (ex.: `ReservaConfirmada`, `VagaLiberada`) circulam só dentro do monólito, entre módulos, via contratos públicos (ver `ARCHITECTURE.md`) — não são expostos como API pública.

## Documentação publicada

OpenAPI/Swagger será publicado pelo próprio back-end ASP.NET Core quando o projeto existir; este documento registra as convenções que o Swagger deve refletir, não o substitui.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| REST, `/api/v1`, Problem Details, kebab-case em inglês | sugestão aprovada | Rodada de fechamento de arquitetura, 2026-12-04 | Contrato de toda a API | — |
| Esquema de sessão (JWT de acesso + refresh rotativo via rewrite do Next.js) | decidido e implementado | Spec 0003, ADR 0009, 2026-12-06 | Afeta front-end e armazenamento de token | — |
| Estratégia de paginação | A DEFINIR | Não decidido | Afeta a spec de descoberta | Bruno |
| Limites numéricos de rate limit (login/sessão) | decidido e implementado | Spec 0003, 2026-12-06 — configurável via `appsettings`, não é mais uma constante | Baixo | — |
