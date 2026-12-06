# Plano — Login, session & protected routes

- **Status:** concluído (Fatias 1-3 implementadas, revisão final do Advisor concluída e correções aplicadas, documentação e ADR atualizados; commit/push e PR como último passo)
- **Slug:** login-session-protected-routes
- **Spec:** `.specs/0003-login-session-protected-routes.md`
- **Data:** 2026-12-06
- **Revisado por:** Advisor (Opus), 2026-12-06 — encontrou 2 bloqueantes na primeira versão deste plano: (1) o cookie cross-site (`SameSite=None`) nunca seria visto pelo middleware do front em produção (domínios diferentes de verdade) e seria bloqueado pelo Safari/iOS (ITP), contrariando a própria métrica de sucesso da spec — **decisão do Bruno: usar rewrite do Vercel** (opção A, ver "Decisões"), que resolve os dois problemas ao custo zero; (2) `/me` sem token não devolvia Problem Details de verdade. Ambos incorporados nesta versão, junto com os itens importantes (condição de corrida na rotação, particionamento do rate limit, sequência de lockout, `middleware.ts`→`proxy.ts`).
- **Revisão final do Advisor (whole-diff, pós-Fatia 3), 2026-12-06:** 2 bloqueantes e 6 importantes, todos corrigidos nesta rodada (ver "Rodada de correção pós-revisão final" abaixo).

## Contexto

Spec 0002 (cadastro/verificação de e-mail) já está implementada e mesclada (`main`). Esta spec constrói sobre ela: só contas com `EmailConfirmed = true` conseguem logar. A spec 0002 já deixou o terreno preparado de propósito — `builder.Services.AddAuthentication()` existe em `Program.cs:71` sem nenhum esquema real; a policy `EmailVerified`/`EmailVerifiedHandler` já existem e funcionam via `UserManager.GetUserAsync(ClaimsPrincipal)`, que lê `ClaimTypes.NameIdentifier` por padrão (`IdentityOptions.ClaimsIdentity.UserIdClaimType`, não alterado por `AddIdentityModule`) — o JWT desta spec só precisa emitir essa claim para a policy continuar funcionando **sem nenhuma alteração no código da spec 0002**.

**Decisão de arquitetura tomada nesta spec, com aprovação explícita do Bruno:** front (Vercel) e back (Render) deixam de se comunicar como dois sites realmente diferentes para as rotas de sessão. Um rewrite do Next.js (`/api/v1/auth/*` → o back) faz o navegador enxergar tudo como mesma origem — o cookie do refresh token vira `SameSite=Lax` (funciona no Safari/iOS), e o `proxy.ts` (novo nome de `middleware.ts` no Next 16.5, que marcou o antigo nome como `deprecated`) passa a enxergar o cookie de verdade, porque ele agora é definido no domínio do próprio front. Isso também elimina a necessidade de `AllowCredentials()` no CORS para essas rotas (a chamada do navegador nunca é cross-origin) e resolve CSRF nelas de graça (`SameSite=Lax` não envia o cookie em `POST` cross-site). O único efeito colateral real é o rate limiter por IP, que passa a ver o hop do Vercel na frente do Render — tratado abaixo.

## Objetivo

Visitante com conta verificada loga (e-mail/senha), ganha uma sessão (access token JWT de 15 min em memória + refresh token rotativo de 30 dias em cookie `httpOnly`), acessa áreas protegidas no front e no back, renova a sessão de forma transparente, e faz logout (invalida o refresh token).

## Não-objetivos

Cadastro/verificação de e-mail (0002, pré-requisito), recuperação/troca de senha (0004 — nota para lá: troca/recuperação de senha devem revogar todas as famílias de refresh token do usuário, já que o JWT não carrega `SecurityStamp`), login social (ADR 0002), perfil completo além do e-mail (0005 — `/perfil` nesta spec mostra só o e-mail, primeiro recurso protegido real, não a tela de perfil completo).

## Usuários e permissões

Usuário com e-mail verificado (`BUSINESS.md`: papel único, sem diferenciação). Visitante sem sessão só acessa rotas públicas.

## Fluxos e estados

Ver spec, seção 5. Caminho feliz: login → sessão estabelecida → acessa `/perfil` → eventualmente logout. Erros: credenciais erradas (mensagem genérica), conta não verificada (mensagem específica, com link para reenvio — reaproveita o fluxo da spec 0002), rate limit excedido. Renovação: access token expira em 15 min, a próxima chamada autenticada renova via refresh transparente, a menos que o refresh também tenha expirado/sido revogado — nesse caso volta para o login.

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1–R8 | Ver `.specs/0003-login-session-protected-routes.md`, seção 4 (não duplicado aqui) | Must | Ver spec |

## Contratos de dados

- **`RefreshToken`** (novo, módulo Identity — **intra-módulo**: `RefreshToken` e `ApplicationUser` pertencem ao mesmo módulo, a FK é configurada normalmente dentro do próprio módulo, sem precisar do arquivo centralizado do host):
  - `Id` (`Guid`), `UserId` (`Guid`, FK para `ApplicationUser.Id`), `FamilyId` (`Guid` — agrupa toda a cadeia nascida do mesmo login; o primeiro token de uma família usa `FamilyId == Id`), `TokenHash` (`string`, SHA-256 do token opaco, sem salt — o token já nasce com 256 bits de entropia aleatória, salt não agrega proteção contra força bruta e impediria buscar pelo índice único), `CreatedAt`, `ExpiresAt` (`DateTimeOffset` — **absoluto por família**: todo filho herda o `ExpiresAt` do token original da família, 30 dias desde o login, nunca estende a cada rotação — uma sessão usada todo santo dia não vira uma sessão eterna), `RevokedAt` (`DateTimeOffset?`), `ReplacedByTokenHash` (`string?` — só para auditoria/depuração; a lógica de rotação **não** "segue a cadeia" a partir dele, ver "Decisões").
  - Índice único em `TokenHash`; índice em `FamilyId` (usado para revogar a família inteira em caso de reuso suspeito).
- **PII/segredos:** o token de refresh (valor opaco) e o JWT de acesso nunca são logados, em nenhuma camada — mesma regra de R8 da spec 0002, estendida aqui. O JWT carrega só `sub`/`ClaimTypes.NameIdentifier` (o Guid do usuário) + `jti` (id único do token, para rastreio se necessário) + `iat`/`exp` — **sem e-mail**, porque o payload de um JWT é legível por qualquer um que o capture (não é criptografado, só assinado).
- **Retenção:** tokens expirados/revogados não são apagados automaticamente nesta spec (dívida técnica aceita, registrada em "Riscos").

## Contratos HTTP

Todos sob `/api/v1/auth/`, mesma `AuthController` da spec 0002 (ganha 4 ações novas), Problem Details para erro, `[AllowAnonymous]` explícito **em cada ação pública** (nunca na classe inteira, que teria `/me` como efeito colateral e anularia seu `[Authorize]`).

**Como o front chama cada endpoint** (ver "Decisões" para o rewrite): `login`/`refresh`/`logout`/`me` são chamados pelo front via caminho **relativo** (`/api/v1/auth/...`, resolvido pelo próprio domínio do front, reescrito por trás pelo Next.js) — nunca via `NEXT_PUBLIC_API_URL` absoluto. `register`/`confirm-email`/`resend-verification` (spec 0002) continuam chamando o back diretamente (`NEXT_PUBLIC_API_URL`), sem mudança — não carregam cookie, não precisam do rewrite.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/login` | `{ email, password }` | `200 OK` `{ accessToken, accessTokenExpiresAt, user: { id, email } }` + `Set-Cookie` do refresh token (`httpOnly`, `SameSite=Lax`, `Secure` fora de `Development`) | `401` Problem Details genérico ("e-mail ou senha incorretos") para credenciais erradas, conta inexistente, **ou conta bloqueada por lockout** (R3, nenhuma dessas três é diferenciável externamente); `403` Problem Details reaproveitando o mesmo `type` "email-not-verified" da spec 0002 (R2) quando a senha está correta mas a conta não está verificada — só alcançável depois de a senha já ter sido validada |
| `POST /api/v1/auth/refresh` | (nenhum corpo; lê o cookie) | `200 OK` `{ accessToken, accessTokenExpiresAt, user: { id, email } }` + `Set-Cookie` rotacionado | `401` Problem Details genérico ("sessão inválida ou expirada") — cookie ausente, token inexistente/expirado, ou reuso de um token já revogado fora da janela de tolerância (revoga a família inteira nesse caso); sempre limpa o cookie numa falha |
| `POST /api/v1/auth/logout` | (nenhum corpo; lê o cookie, se existir) | **Sempre `200 OK`** (idempotente, mesmo princípio de R9 da spec 0002) — revoga só o token apresentado (não a família), limpa o cookie | (nenhum — sempre 200) |
| `GET /api/v1/auth/me` | — (cabeçalho `Authorization: Bearer <access token>`) | `200 OK` `{ id, email }` — primeiro endpoint de negócio protegido de verdade do projeto (`[Authorize]`, esquema JWT default + policy `EmailVerified` como defesa em profundidade, reaproveitando a policy/handler da spec 0002 sem alterá-los) | `401` com Problem Details real (`application/problem+json`) sem token/token inválido/expirado — ver "Decisões", item do `JwtBearerEvents.OnChallenge` |

## Integrações

Nenhuma integração externa nova. Reaproveita Hangfire/Resend (0002, não tocados), o rate limiter nativo do ASP.NET Core (0002, reparticionado — ver Decisões), a policy `EmailVerified`/handler (0002, não alterados).

## Decisões e premissas

### Arquitetura de domínio/cookie (a decisão do Bruno)

- **Decisão (arquitetural, registrar em ADR 0009):** rewrite do Next.js (`next.config.js`/`rewrites()`) encaminha `/api/v1/auth/:path*` para o back (`API_ORIGIN`, variável nova, só server-side, nunca `NEXT_PUBLIC_*` — não deve vazar para o bundle do cliente). O navegador só fala com o domínio do próprio front para essas rotas; o Next.js (rodando no Vercel) repassa a chamada para o Render por trás dos panos e devolve a resposta (incluindo `Set-Cookie`) como se fosse sua. Funciona em `next dev` localmente também (não é um recurso exclusivo do Vercel), então o E2E do Playwright já exercita o mecanismo real, não uma simulação.
  - **Cookie do refresh token:** `SameSite=Lax` em **todos** os ambientes agora (deixa de precisar de `None`); `Secure=true` fora de `Development` (em dev, sobre `http://localhost`, seguiria funcionando mesmo com `Secure=true` já que o rewrite faz tudo parecer `http://localhost:3000`, mas manter `Secure=false` em dev evita qualquer fricção com HTTPS local). `SameSite=Lax` também resolve CSRF nessas rotas de graça: um cookie `Lax` não é enviado em requisições `POST` cross-site, só em navegação de nível superior (`GET`) — não precisa de token CSRF adicional.
  - **CORS não muda** para estas 4 rotas (a chamada nunca é cross-origin do ponto de vista do navegador) — a política de CORS existente (`Development`-only, `http://localhost:3000`, sem `AllowCredentials`) continua servindo só `register`/`confirm-email`/`resend-verification`/`health`, exatamente como hoje; **não precisa de nenhuma mudança nesta spec**.
  - **Efeito colateral — rate limiting por IP:** em produção, o Render passa a ver as requisições chegando do Vercel (mais um hop na frente do que via antes). `ForwardedHeadersOptions.ForwardLimit` (hoje `1`, spec 0002) precisa processar **mais um hop**. Como não há deploy real ainda para confirmar o número exato, o valor vira **configurável** (`ForwardedHeaders:ForwardLimit`, int, default `2` neste plano — melhor palpite dado o rewrite) em vez de uma constante no código — ajustável sem redeploy de código quando o comportamento real do Render/Vercel for confirmado. Registrado como desvio aceito (mesma categoria de "precisa validação contra infraestrutura real ainda não provisionada").
- **Decisão (arquitetural, registrar em ADR 0009):** `proxy.ts` (não `middleware.ts` — o Next.js 16.5 já instalado marca `middleware.ts` como `deprecated`, renomeado para `proxy.ts`; usar o nome atual). Continua em **duas camadas**, mas agora as duas funcionam de verdade: (1) `proxy.ts`, no edge, vê o cookie do refresh token (mesmo domínio agora) e redireciona para `/login?redirect=<rota>` se ausente — não decide sozinho se o token ainda é válido, só a presença; (2) `AuthProvider` no cliente tenta uma renovação silenciosa ao montar (`POST /api/v1/auth/refresh` relativo); se falhar, marca anônimo e redireciona. Lista de rotas protegidas vem de um único array/constante (`PROTECTED_ROUTE_PREFIXES`) usado no `config.matcher` do `proxy.ts` — uma spec futura só adiciona um prefixo novo à lista, não reescreve o arquivo.
- **Decisão:** `redirect` da query string de `/login` só é aceito se começar com exatamente um `/` (não `//`, não `/\`, não uma URL absoluta) — previne open redirect; caso contrário, cai para `/`.

### JWT e autenticação

- **Decisão (arquitetural, registrar em ADR 0009):** access token JWT (HS256), 15 min, chave simétrica via `JWT_SIGNING_KEY` (variável simples, sem seção aninhada, mesmo padrão de `RESEND_API_KEY`). Comprimento mínimo validado por **bytes UTF-8**, não por contagem de caracteres (`Encoding.UTF8.GetByteCount(key) >= 32`, 256 bits). Fail-closed fora de `Development` (mesmo padrão do `RESEND_API_KEY`/ADR 0008): chave ausente ou curta demais impede o host de subir. `JWT_ISSUER`/`JWT_AUDIENCE` **não** são variáveis de ambiente (abririam espaço para erro de configuração sem nenhum ganho real agora) — são constantes no código (`"fecha11-api"`/`"fecha11-web"`). `MapInboundClaims` continua no padrão (`true`) — o `sub` emitido também vira `ClaimTypes.NameIdentifier` automaticamente, mas o token já inclui `ClaimTypes.NameIdentifier` explicitamente de qualquer forma, então o comportamento é robusto independente dessa configuração (redundante de propósito, não depende de um detalhe de mapeamento do middleware). `ClockSkew = TimeSpan.Zero` explícito (o default de 5 min tornaria "access token expirado" um teste lento e R4 difícil de provar de verdade). `AccessTokenLifetime` fica configurável via `JwtOptions` (não só uma constante), para os testes poderem usar um valor curto (ex. 2 segundos) sem esperar 15 minutos reais.
- **Decisão:** `AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(...)` em `Program.cs` (hoje `AddAuthentication()` está lá sem esquema nenhum, linha 71) — define o esquema default. `AuthorizationGateTestFactory` (teste da spec 0002) já sobrescreve o esquema default em `ConfigureTestServices` e continua funcionando sem alteração.
- **Decisão (resolve o bloqueante do Advisor sobre R7/Problem Details):** `JwtBearerOptions.Events.OnChallenge` customizado — chama `context.HandleResponse()`, escreve `401` via `IProblemDetailsService` (mesmo padrão já usado por `ProblemDetailsAuthorizationMiddlewareResultHandler`, spec 0002, que só trata o caso `Forbidden`/403 e continua intocado), mantendo o cabeçalho `WWW-Authenticate`. Sem isso, `/me` sem token devolveria um `401` de corpo vazio, não o Problem Details que R7 exige.
- **Decisão:** `[AllowAnonymous]` em cada ação pública da `AuthController` (`register`, `confirm-email`, `resend-verification`, `login`, `refresh`) — nunca no nível da classe (anularia o `[Authorize]` de `/me`). Hoje isso é só documental (não existe `FallbackPolicy` global exigindo autenticação por padrão), mas protege contra uma mudança futura que adicione uma sem intenção de quebrar essas rotas.

### Rate limiting

- **Decisão (corrige um problema real apontado pelo Advisor):** a policy de rate limit deixa de ser uma só para a classe inteira. `RateLimiterPolicyNames` ganha uma segunda policy, `SessionMaintenance` (nome indicativo), aplicada via `[EnableRateLimiting]` **por ação** em `refresh`/`logout`/`me` (mais generosa, ex. `30/min` configurável), enquanto `register`/`login`/`confirm-email`/`resend-verification` continuam na policy original `AuthEndpoints` (mais restrita, sensível a força bruta). Sem essa separação, um usuário legítimo que recarrega a página 2-3 vezes (cada carga faz `refresh`+`me`) esgotaria o mesmo orçamento de 5/min que protege o `login` contra força bruta.
- **Decisão (já identificada como necessária desde a spec 0002, resolvida agora):** o limite de cada policy (`PermitLimit`) é configurável via `appsettings` (`RateLimiting:AuthEndpoints:PermitLimit`, `RateLimiting:SessionMaintenance:PermitLimit`), com `appsettings.Development.json` sobrescrevendo para valores bem mais altos (ex. `100`) — produção continua nos valores restritivos por padrão. Resolve de vez a limitação de orçamento de E2E que já restringiu a cobertura da spec 0002 e que se repetiria aqui.

### Login: ordem de checagem e lockout

- **Decisão (sequência exata, para não deixar o Dev inventar):**
  1. Localizar o usuário pelo e-mail normalizado.
  2. **Usuário não encontrado:** rodar `IPasswordHasher<ApplicationUser>.VerifyHashedPassword` contra um **hash fixo pré-computado** de uma senha fictícia (não `CheckPasswordAsync` num `ApplicationUser` falso em memória, que pode seguir um caminho de código diferente) — só para manter o tempo de resposta parecido com o caminho de usuário real, mitigando um oráculo de tempo que revele existência de conta. Resultado sempre `401` genérico, independente do que o hasher disser.
  3. **Usuário encontrado:** `IsLockedOutAsync` → se `true`, `401` genérico (mesma mensagem de senha errada — não abre um canal lateral que diferencie "existe mas bloqueada" de "não existe").
  4. `CheckPasswordAsync`; se falhar, `AccessFailedAsync` (conta a tentativa, aciona o lockout automático do Identity se atingir o limite) → `401` genérico.
  5. Se a senha estiver certa: `ResetAccessFailedCountAsync` → checar `EmailConfirmed`.
  6. `EmailConfirmed == false` → `403` "email-not-verified".
  7. Senão: emitir tokens, `200`.
  - `options.Lockout` fica nos valores default do Identity (`MaxFailedAccessAttempts = 5`, `DefaultLockoutTimeSpan = 5 min`) — registrado explicitamente no plano (não é um detalhe implícito), ajustável depois sem quebrar contrato. **Risco aceito:** isso abre uma forma limitada de negação de serviço (5 tentativas erradas por um atacante bloqueiam a conta real por 5 min) — trade-off conhecido do lockout do Identity, registrado em "Riscos".

### Refresh token: rotação, corrida e detecção de reuso

- **Decisão (corrige um bug de corrida real apontado pelo Advisor — atomicidade):** a revogação do token apresentado é uma **atualização condicional** no banco (`ExecuteUpdateAsync` com `Where(rt => rt.Id == id && rt.RevokedAt == null)`, checando a quantidade de linhas afetadas), nunca um "ler depois escrever" sem proteção. Se `0` linhas forem afetadas, outra requisição já revogou esse token um instante antes — trata como "já revogado" (próximo item), não como sucesso.
- **Decisão (corrige o segundo bug de corrida apontado pelo Advisor — duas abas concorrentes divergindo a cadeia):** em vez de "seguir a cadeia até o token ativo e rotacionar de novo a partir dele" (desenho descartado por ter um bug real: duas respostas concorrentes acabariam devolvendo cookies diferentes, e o perdedor ficaria com um cookie órfão que, mais tarde, pareceria um reuso malicioso), a janela de tolerância usa um **cache de curta duração** (`IMemoryCache`, built-in do ASP.NET Core, sem pacote novo), com TTL de 30s:
  - Ao rotacionar com sucesso (token X → token Y), além de persistir a revogação de X no banco, grava `graceCache[hash(X)] = { refreshTokenPlaintext: Y, accessToken, accessTokenExpiresAt, user }`, válido por 30s.
  - Se depois disso o mesmo token X for apresentado de novo (uma segunda aba que também tentou renovar ao mesmo tempo): se `graceCache[hash(X)]` ainda existir, devolve **exatamente a mesma resposta** (mesmo `Set-Cookie` com o valor de Y, mesmo access token) — as duas abas convergem para o mesmo cookie, sem gerar um terceiro token nem deixar nada órfão.
  - Se `graceCache[hash(X)]` não existir mais (TTL expirado, ou — limitação aceita — a instância do processo que atendeu a rotação original não é a mesma que recebeu a segunda chamada, relevante só se o back escalar para múltiplas instâncias; hoje é uma única instância, free tier, ADR 0005) → trata como reuso real fora da janela: revoga a **família inteira** (`FamilyId`), responde `401` genérico, limpa o cookie.
  - `ReplacedByTokenHash` continua sendo gravado no banco, mas só para auditoria/depuração — a lógica de decisão usa o cache acima, não essa coluna.
  - **Limitação aceita, registrada:** o cache em memória não é compartilhado entre instâncias do processo. Se o back escalar horizontalmente no futuro, a janela de tolerância precisa de um cache distribuído (ex. Redis) — fora do orçamento/escopo atual (hospedagem single-instance, ADR 0005).
- **Decisão:** o `refresh` também recusa (mesmo `401` genérico) se o usuário associado ao token não existir mais, estiver bloqueado (`IsLockedOutAsync`) ou tiver `EmailConfirmed == false` — defesa em profundidade contra o estado da conta mudar entre o login e um refresh posterior.
- **Decisão (front-end):** `AuthProvider` (renovação silenciosa ao montar) e `apiFetch` (retentativa automática num `401`) compartilham **uma única promise de renovação em voo** (uma variável de módulo, não uma lib nova) — evita duas chamadas de `refresh` concorrentes partindo da mesma aba (relevante até em desenvolvimento, já que o React 19 em `StrictMode` invoca efeitos duas vezes). Isso não substitui o cache de graça do back (que resolve a corrida entre abas/dispositivos diferentes), só evita o caso mais comum (a mesma aba disparando duas chamadas por engano).

### `/me` e o front

- **Decisão:** `/api/v1/auth/me` devolve só `{ id, email }` — não inclui `fullName`/outros dados de perfil (exigiria um novo contrato de leitura cross-módulo com o módulo Users, fora do escopo desta spec; perfil completo é a spec 0005). Para evitar uma chamada extra a `/me` logo após `login`/`refresh`, as respostas desses dois endpoints já incluem `user: { id, email }` diretamente.
- **Decisão:** no front, um `403` "email-not-verified" na tela de login mostra um link para `/verifique-seu-email` (reaproveita o fluxo de reenvio já existente da spec 0002) em vez de só uma mensagem estática.

## Abordagem

1. **Login + JWT + `/me` protegido de verdade (R1, R2, R3, R7, R8 parcial):** `RefreshToken` (entidade, migration), `JwtOptions`, `AddJwtBearer` no host (com `OnChallenge`→Problem Details), `LoginUseCase` (sequência completa de lockout/confirmação), `GetCurrentUserUseCase`, `POST /api/v1/auth/login`, `GET /api/v1/auth/me`, rate limit reparticionado + configurável. Esta fatia já prova que o token funciona de ponta a ponta (login → token → `/me` autenticado), não só "200 + tokens".
2. **Renovação e logout (R4, R5):** rotação com atualização condicional + cache de graça (30s) + detecção de reuso por família, `POST /api/v1/auth/refresh`, `POST /api/v1/auth/logout`.
3. **Front-end: rewrite, sessão, rota protegida, E2E (R1, R4, R5, R6):** rewrite do Next.js para `/api/v1/auth/*`, `proxy.ts`, `AuthProvider`/`apiFetch` (com single-flight de refresh), `/login`, `/perfil`, E2E Playwright.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Login: `RefreshToken` + JWT + `AddJwtBearer` + `LoginUseCase` + `/me` protegido | R1, R2, R3, R7, R8 | Integração (login válido → 200 + tokens + `user`; senha errada e usuário inexistente → mesmo 401 genérico, tempo de resposta não deve denunciar a diferença de forma grosseira; senha certa + não verificado → 403 email-not-verified; 5 tentativas erradas → lockout, mesma mensagem; `/me` sem token → 401 `application/problem+json`; `/me` com token válido → 200; nenhuma senha/token em log). **Atenção:** o novo fail-fast de `JWT_SIGNING_KEY` fora de `Development` precisa ser injetado nas fábricas de teste já existentes da spec 0002 que sobem um host "Production-like" (ex. `VerificationTestFactory`), senão elas quebram pelo motivo errado | **concluída** — 39/39 testes verdes (`dotnet build`/`test`/`format --verify-no-changes` limpos). `RefreshToken` (entidade+migration), `JwtOptions`/`JwtTokenGenerator`/`RefreshTokenHasher`, `AddJwtBearer`+`OnChallenge`→Problem Details, fail-closed de `JWT_SIGNING_KEY`, `LoginUseCase` (sequência completa de lockout/dummy-hash/confirmação), `GetCurrentUserUseCase`, `POST /login`+`GET /me`, rate limit particionado (`AuthEndpoints`/`SessionMaintenance`, `PermitLimit` configurável). Dois testes pré-existentes (rate limit em Development) ajustados pelo Tester para injetar o limite explicitamente, já que o default de Development subiu para 100 — justificado, não é bug. Cookie `fecha11_refresh`. Não coberto (registrado, não bloqueante): teste de timing do dummy-hash (instável em CI) e verificação do atributo `Secure` do cookie fora de Development. |
| 2 | Renovação, logout | R4, R5 | Integração (refresh válido rotaciona e invalida o anterior; apresentar o mesmo token revogado dentro de 30s devolve a MESMA resposta, sem gerar um terceiro token; fora da janela, revoga a família inteira e qualquer token da família para de funcionar; duas chamadas de refresh verdadeiramente concorrentes com o mesmo token não duplicam a rotação — teste de corrida real, não só sequencial; logout sempre 200 e realmente invalida; refresh recusa se o usuário está bloqueado/não confirmado) | **concluída** — 48/48 testes verdes (suíte inteira). `RefreshTokenRotationCache` (cache de graça 30s) + `RefreshSessionUseCase` (atualização condicional + `HandleAlreadyRevokedAsync`) + `LogoutUseCase` + `POST /refresh`/`POST /logout`. **Bug de corrida real encontrado pelo Tester em `Task.WhenAll` de verdade** (janela entre o `ExecuteUpdateAsync` vencedor e o `Store()` no cache — a perdedora podia achar "já revogado, cache vazio" e derrubar a família inteira por engano) — corrigido com um lock por hash do token (`AcquireRotationLockAsync`, `ConcurrentDictionary<string, SemaphoreSlim>` em `RefreshTokenRotationCache`) cobrindo toda a sequência de `RefreshSessionUseCase.ExecuteAsync`; reconfirmado com 25 rodadas de corrida real sem falha. Dívida aceita, documentada: o dicionário de locks não tem eviction (cresce com o nº de tokens já rotacionados desde o start do processo — aceitável para o volume esperado, revisar se virar problema real). |
| 3 | Front-end: rewrite, `proxy.ts`, sessão, `/login`, `/perfil`, E2E | R1, R4, R5, R6 (UI) | Vitest do formulário de login e do `AuthProvider`/`apiFetch` (single-flight); Playwright do caminho feliz completo (login → `/perfil` → reload da página prova a renovação silenciosa via o cookie, não via estado do React → logout → `/perfil` redireciona de novo) e do caminho de redirecionamento (visitante → `/perfil` → `proxy.ts` redireciona para `/login?redirect=/perfil` → após logar, volta para `/perfil`); confirmar que o rewrite realmente é exercitado (ex. inspecionar que a chamada de rede do navegador foi para o domínio do front, não para o back diretamente) | **concluída** — `next.config.ts` (rewrite, `API_ORIGIN`), `proxy.ts` (presença do cookie, `PROTECTED_ROUTE_PREFIXES`), `lib/session.ts` (access token em memória + single-flight de refresh + `apiFetch` com retry em 401), `lib/auth-context.tsx` (`AuthProvider`/`useAuth`), `/login`, `/perfil`. 31/31 Vitest + 8/8 Playwright (saúde, cadastro, login) verdes; lint/build limpos. **Bug real encontrado pelo Tester** (corrida entre o `useEffect` de redirecionamento automático de `/perfil` e a navegação explícita de logout — o `redirect=/perfil` vazava para o próximo login) — corrigido com uma ref (`isLoggingOutRef`) que distingue logout explícito de sessão invalidada, reconfirmado com o E2E do caminho feliz passando de ponta a ponta. |

## Rodada de correção pós-revisão final

Depois das 3 fatias concluídas, o Advisor revisou o diff inteiro contra a spec e o plano e encontrou:

- **B1 (bloqueante, corrigido):** `ForwardedHeadersOptions.ForwardLimit` continuava fixo em `1` em `Program.cs`, apesar do plano (seção "Decisões") já descrevê-lo como configurável com default `2` (o rewrite do Vercel adiciona um hop). Corrigido: `builder.Configuration.GetValue("ForwardedHeaders:ForwardLimit", 2)`.
- **B2 (bloqueante, corrigido):** `isSafeRedirectTarget` em `web/app/login/page.tsx` validava só o prefixo da string (`startsWith("/")`), insuficiente contra open redirect — o parser de URL do navegador (WHATWG) remove caracteres de controle (ex. `%09`/`%0A`) de qualquer posição antes de resolver a URL, então um valor como `/\t/evil.example.com` passava na checagem de prefixo mas resolvia para outro host na navegação real. Corrigido: `resolveSafeRedirectTarget`, que resolve o valor contra `window.location.origin` com `new URL(...)` e compara a origem resultante.
- **I1 (importante, corrigido):** o branch de `IsLockedOutAsync` em `LoginUseCase` retornava `401` sem rodar o hash fictício, abrindo um canal lateral de tempo que distinguia "conta bloqueada" de "senha errada". Corrigido: o branch de lockout agora roda o mesmo `VerifyHashedPassword` contra o hash fixo antes de retornar.
- **I2+I3 (importantes, corrigidos):** o lock de `RefreshSessionUseCase` era por hash do token (não por família) e era adquirido antes de uma pré-checagem de existência, permitindo crescimento ilimitado do dicionário de locks com entradas forjadas. Corrigido: lock agora é por `FamilyId`, adquirido só depois de uma pré-checagem de existência sem lock, com releitura do estado dentro do lock.
- **I5 (importante, corrigido):** `LogoutUseCase` não invalidava o cache de graça do token revogado — uma janela rara em que um `refresh` concorrente ao `logout` ainda enxergaria a sessão como válida por até 30s. Corrigido: `RefreshTokenRotationCache.Invalidate(hash)` chamado no logout quando o token revogado tinha uma linha ativa.
- **I6 (importante, corrigido):** o front-end não tinha estado para `429` no login, caindo no genérico de erro de rede. Corrigido: `LoginResult`/`SubmitState` ganharam `"rate-limited"`, com mensagem própria.
- **I8 (importante, mitigado; limitação residual aceita):** `logout()` podia correr na frente de uma renovação em voo (disparada pelo mount ou por um `apiFetch` concorrente) e ela reescrever o cookie/token depois do logout. Mitigado com `waitForPendingRefresh()` chamado no início de `logout()`. **Limitação aceita, não corrigida:** `isLoggingOutRef` (ver Fatia 3) nunca é resetada após um logout bem-sucedido, e `apiFetch` zera o token localmente num refresh falho sem notificar o `AuthProvider` (o `status` React só é corrigido no próximo render que consulte `auth.status`) — ambos de impacto baixo (a página recarrega ou redireciona logo depois nos dois casos reais) e registrados aqui como dívida técnica, não como bug ativo.
- **I4 (importante, não corrigido; limitação aceita):** se o processo morrer exatamente entre o `ExecuteUpdateAsync` da revogação e a gravação no `RefreshTokenRotationCache`, a próxima apresentação do mesmo token é tratada como reuso fora da janela (revoga a família, força novo login) — é o lado fail-closed do trade-off, preferível a fail-open (que arriscaria aceitar um token revogado), mas significa que uma morte do processo nesse instante exato derruba a sessão do usuário. Aceito como limitação; não há ação pendente.
- **Cobertura de teste fechada nesta rodada (Tester, back-end):** R4 ponta a ponta (expiração real do access token via `JwtOptions` encurtado por `PostConfigure`, não por mudança em código de produção → `/me` 401 → `/refresh` → `/me` 200 com token novo); R8 (login também é limitado por rate limit, não só `register`); refresh recusa conta bloqueada sem revogar o token; logs sem segredo cobrindo também login com falha, refresh bem-sucedido e logout (antes só cobria login com sucesso). Mais um achado **pré-existente, fora desta spec**, corrigido de passagem: `HealthEndpointTests` subia um Hangfire server real sem `Hangfire:StartServer=false`, e no shutdown ele tentava logar via `EventLog` do Windows já descartado, abortando `dotnet test` da solução inteira — corrigido alinhando as duas fábricas desse arquivo às demais (todas já desligavam o Hangfire server).
- **Cobertura de teste fechada nesta rodada (Tester, front-end):** `web/lib/session.ts` (dedupe de `refreshSession`, retry de `apiFetch` num 401 — sucesso e falha —, `waitForPendingRefresh` nos dois ramos), isolado via `vi.resetModules()` + reimportação dinâmica por teste (estado de módulo).
- **Contagem final:** back-end 52/52 (`dotnet build`/`test`/`format --verify-no-changes` limpos); front-end 41/41 Vitest + 8/8 Playwright (lint/build limpos) — reconfirmado pela sessão principal rodando os gates inteiros de novo após o relatório dos Testers, não só aceitando o relato.

## Arquivos previstos

- `src/Modules/Identity/Domain/RefreshToken.cs`.
- `src/Modules/Identity/Infrastructure/RefreshTokenConfiguration.cs`.
- `src/Modules/Identity/Infrastructure/Authentication/{JwtOptions,JwtTokenGenerator,RefreshTokenHasher,RefreshTokenRotationCache}.cs` (nomes indicativos — `RefreshTokenRotationCache` encapsula o `IMemoryCache` de 30s).
- `src/Modules/Identity/Application/{LoginUseCase,RefreshSessionUseCase,LogoutUseCase,GetCurrentUserUseCase}.cs`.
- `src/Modules/Identity/Presentation/Controllers/AuthController.cs` (estendido, 4 ações novas, `[AllowAnonymous]` por ação).
- `src/Modules/Identity/Presentation/IdentityModuleExtensions.cs` (registra `JwtOptions`, `IMemoryCache`, serviços novos, segunda policy de rate limit).
- `src/Api/Program.cs` (alterado: `AddJwtBearer` com `OnChallenge`, fail-fast de `JWT_SIGNING_KEY`, `ForwardedHeaders:ForwardLimit` configurável).
- `src/Api/Infrastructure/Migrations/*AddRefreshTokens*` (nova).
- `.adrs/0009-esquema-de-sessao-jwt.md` (já criado, será atualizado com o desenho final do cookie/rewrite/cache de graça antes do commit).
- `web/next.config.js` (ou `.ts`, o que já existir — rewrite de `/api/v1/auth/*`).
- `web/proxy.ts` (novo — substitui o nome `middleware.ts`, já deprecated no Next 16.5 instalado), `web/lib/{api,auth-context}.ts(x)`, `web/app/login/page.tsx`, `web/app/perfil/page.tsx`, `web/app/layout.tsx` (alterado, envolve com `AuthProvider`), `web/e2e/login.spec.ts`.

## Testes

- **Integração:** banco real (Docker) para login (certo/errado/não-verificado/lockout), rotação de refresh (feliz/corrida real concorrente/reuso malicioso fora da janela), logout, `/me` protegido com Problem Details real.
- **E2E:** Playwright, caminho feliz (login → área protegida → reload → logout) e caminho de redirecionamento (visitante → rota protegida → login → volta à rota original), confirmando que o rewrite é mesmo exercitado.
- **Manual:** checklist de `QA.md` nas 2 telas novas (`/login`, `/perfil`).

## Riscos e rollback

- **Risco:** chave de assinatura JWT fraca/ausente em produção — mitigado com fail-closed.
- **Risco (aceito, documentado):** lockout do Identity permite negação de serviço limitada contra uma conta específica (5 tentativas erradas por um atacante bloqueiam o dono por 5 min) — trade-off conhecido do mecanismo, mitigado em parte pelo rate limit por IP, mas não eliminado.
- **Risco (aceito, documentado):** o cache de graça de 30s é por instância do processo — não se sustenta se o back escalar para múltiplas instâncias; revisar com um cache distribuído se isso acontecer.
- **Risco (aceito, documentado):** `ForwardedHeaders:ForwardLimit = 2` é o melhor palpite para o rewrite via Vercel; precisa de confirmação contra o comportamento real do Render/Vercel assim que houver deploy real — por isso é configurável, não uma constante.
- **Dívida aceita:** tokens de refresh expirados/revogados não são limpos automaticamente nesta spec.
- **Como reverter:** reverter a migration (`dotnet ef database update <migration anterior>`) e os commits desta spec.

## Critério de pronto

- [x] Login, renovação, logout e `/perfil` protegido funcionando de ponta a ponta, com banco real, exercitando o rewrite de verdade (não uma simulação).
- [x] E2E Playwright dos dois caminhos (feliz e redirecionamento) passando.
- [x] Nenhuma senha, access token ou refresh token em log.
- [x] Duas chamadas de `refresh` verdadeiramente concorrentes com o mesmo token convergem para o mesmo resultado (prova automatizada de corrida real, não só sequencial).
- [x] Reuso de refresh token fora da janela de 30s revoga a família inteira (prova automatizada).
- [x] `/me` sem token devolve `401` com Problem Details real (`application/problem+json`), não corpo vazio.
- [x] Fora de `Development`, ausência de `JWT_SIGNING_KEY` impede o host de subir.
- [x] ADR 0009 registrado e atualizado com o desenho final (cookie `SameSite=Lax` via rewrite, cache de graça, `ForwardLimit` configurável, lock por família, invalidação no logout).
- [x] Documentação atualizada: `API.md` (tira "A DEFINIR" de esquema de sessão, documenta os 4 endpoints novos), `SECURITY.md` (tira "A DEFINIR" do rate limit de login, estende a regra de nunca logar para o refresh token), `DATA.md` (entidade `RefreshToken`, índices, dívida de retenção), `INFRASTRUCTURE.md` (`JWT_SIGNING_KEY`, `API_ORIGIN`, `RateLimiting:*`, `ForwardedHeaders:ForwardLimit`), `ARCHITECTURE.md` (módulo Identity agora emite/valida sessão).
- [ ] **Fora do escopo desta spec, registrado como desvio aceito:** validação do comportamento real de `ForwardLimit`/cookie contra os domínios reais do Vercel/Render em produção (sem deploy real provisionado ainda); purge periódico de refresh tokens expirados/revogados; cache distribuído para o cache de graça, caso o back escale.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Esquema de domínio/cookie (rewrite do Vercel vs. domínio próprio vs. aceitar as limitações do cross-site) | Alto — já resolvida | Não, já decidida pelo Bruno nesta rodada | Bruno (decidido) |
| Duração exata dos tokens, limites do rate limit, duração do lockout | Baixo | Não | Bruno, pode ajustar depois sem quebrar contrato |
