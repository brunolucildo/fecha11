# Plano — Public explore (listagem sem conta)

- **Status:** concluído (2026-12-18). Verificação manual feita e ADR 0035 aceita por Bruno; mesclado na `main`.
- **Slug:** 0031-public-explore
- **Spec:** `.specs/0031-public-explore.md`
- **Data:** 2026-12-13

## Contexto

`/explorar` é rota protegida (`web/proxy.ts`), `GET /api/v1/matches` e `POST /api/v1/matches/search-location` exigem a policy `EmailVerified` (atributo no nível da classe `MatchesController`, `src/Modules/Matches/Presentation/Controllers/MatchesController.cs`), e `web/app/explorar/page.tsx` redireciona o anônimo ao login. O item da listagem (`MatchListItemResponse`) tem 18 campos, incluindo `latitude`/`longitude` aproximadas (ADR 0022), `organizerRating`, `fromMyGroups` e `isFeatured`. Precedente de exceção pública: `GET /api/v1/matches/{id}/preview` (`[AllowAnonymous]`, rate limit `MatchPreview` por IP). A spec `0030` (PR #42, branch `feat/0030-global-navigation-home`, ainda não mesclada) já criou a navegação global; esta branch parte dela.

## Objetivo

O visitante sem sessão abre `/explorar`, vê a listagem (sem coordenadas), filtra e busca por localização (GPS ou endereço digitado) com limite por IP; clicar numa partida leva ao login e volta ao detalhe; o logado não muda.

## Não-objetivos

Detalhe público; reserva, chat etc. para anônimo; coordenadas e mapa para anônimo; SEO/indexação; mudanças na resposta ou nos limites do logado; novo cadastro/login.

## Usuários e permissões

- **Anônimo** (sem `Authorization`): listagem sem `latitude`/`longitude`; busca de endereço; nada mais.
- **Logado e verificado** (token válido): igual a hoje.
- **Token presente e inválido/expirado:** `401` (nunca a projeção anônima), para o front renovar a sessão.
- Usuário com token válido e e-mail não verificado não existe na prática (o login recusa); se aparecer, mantém `403` como hoje (premissa da spec).

## Fluxos e estados

Caminho feliz, vazio, carregando, erro, `429`, GPS negado: conforme spec seção 5. Mapa para anônimo: convite a entrar (`/login?redirect=%2Fexplorar%3Fview%3Dmapa`), sem chamada de mapa.

## Requisitos

R1–R15 em `.specs/0031-public-explore.md` (seções 4 e 6); mapeamento por fatia abaixo.

## Contratos de dados

- Resposta anônima: 16 chaves por item (as 18 menos `latitude` e `longitude`), tipo de resposta próprio sem essas propriedades (JSON sem as chaves, não `null`).
- Nenhuma tabela nova, nenhuma migration. Nenhum dado pessoal novo; a localização continua só na query (não persistida, não logada).
- Nova chave de configuração: `RateLimiting:PublicMatchList:PermitLimit` (padrão `60`, janela de 1 min por IP, só anônimo).

## Integrações

Google Geocoding (via `search-location`) passa a ser alcançável por anônimo: limite por IP da policy existente `LocationSearch` (chave `RateLimiting:LocationSearch:PermitLimit`, que particiona por usuário e, sem usuário, por IP) e os caminhos de falha atuais (`400`, `429`, `503`); teto de gasto/cota diária no Google Cloud é manual (P-4).

## Decisões e premissas

- **Decisão (Bruno, 2026-12-13):** exceção à regra 1 de `BUSINESS.md`; sem coordenadas; GPS e endereço permitidos; 60/min por IP; clique leva ao login; `distanceKm` igual ao logado; `organizerRating`/`isFeatured`/`fromMyGroups` mantidos.
- **Decisão técnica:** o `[Authorize]` da classe continua; `GetAll` e `SearchLocation` ganham `[AllowAnonymous]`. Para R4, a ação verifica: se há cabeçalho `Authorization` e o usuário não está autenticado, devolve `401` com o mesmo Problem Details de `OnChallenge`; se está autenticado, avalia a policy `EmailVerified` pelo `IAuthorizationService` (mantendo `403` como hoje). **Mecanismo (Advisor):** com `[AllowAnonymous]` e token inválido o ASP.NET deixa `User` anônimo e não desafia; por isso a ação faz: se `Request.Headers.Authorization` não está vazio e `User.Identity?.IsAuthenticated != true` → `return Challenge();` (dispara o `OnChallenge` existente: mesmo Problem Details `unauthenticated` e `WWW-Authenticate`; vale também para cabeçalho vazio/não-Bearer, só a ausência é anônimo); se autenticado → `IAuthorizationService.AuthorizeAsync(User, Policies.EmailVerified)`; se falhar, **não usar `Forbid()`** (devolveria 403 de corpo vazio): emitir o Problem Details `email-not-verified` (mesmo type/title/detail de `ProblemDetailsAuthorizationMiddlewareResultHandler`) no controller ou em helper em `Shared`, sem o módulo Matches referenciar Identity (ADR 0003/0007). Para anônimo, `CallerUserId = default` e `FromMyGroups = false` (hoje `Guid.Parse(User.FindFirstValue(...)!)` daria 500).
- **Decisão técnica:** tipo de resposta separado para anônimo (`PublicMatchListItemResponse`), sem `latitude`/`longitude`.
- **Decisão técnica:** a policy de rate limit da listagem decide por `User.Identity?.IsAuthenticated == true` → `GetNoLimiter`; senão partição por `RemoteIpAddress?.ToString() ?? "unknown"` (nunca pela presença do cabeçalho: token inválido consome a cota do IP). `UseRateLimiter` roda depois de autenticação/autorização (Program.cs ~953-966). `appsettings.Development.json` ganha `RateLimiting:PublicMatchList:PermitLimit` = 1000 (como `MatchPreview`), pois testes e E2E vêm do mesmo IP.
- **Decisão técnica:** a projeção anônima usa tipos próprios (`PublicMatchListItemResponse` e `PublicListMatchesResponse`), sem herança nem `double?`+`JsonIgnore` (não muda o contrato do logado); `[ProducesResponseType]` do tipo público. `GetAll` responde com `Cache-Control: no-store` e `Vary: Authorization`.
- **Decisão técnica (front):** `NavItem` ganha `session: "any"` ou entrada própria para anônimo (ordem Explorar, Entrar, Criar conta); a home **não** ganha CTA de Explorar (a spec só pede o item de navegação).
- **Premissa:** `fromMyGroups` é ignorado para anônimo (spec, seção 11).
- **Premissa:** `noindex` via `layout.tsx` de servidor da rota `/explorar`.
- **Dependência:** o item "Explorar" para anônimo na navegação (R14) edita `web/lib/nav-items.ts` e os testes da 0030 que afirmam "anônimo sem Explorar".

## Abordagem

1. Back-end: `[AllowAnonymous]` em `GetAll` e `SearchLocation`, checagem de token (R4) e da policy para autenticados, projeção anônima, policy de rate limit `PublicMatchList`, chave de configuração e sobrescrita de desenvolvimento.
2. Front-end: tirar `/explorar` do `proxy.ts` (inclusive `keepMapView` e o `matcher`); na página, não redirecionar anônimo e buscar a lista também sem sessão (espera o estado resolver); convite no lugar do mapa; esconder "minha turma"; estados e mensagem de `429`; `layout.tsx` com `robots: noindex`; "Explorar" na navegação do anônimo.
3. Testes e documentação.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
| - | ----- | ---------- | ------ | ------ |
| 1 | Back-end: listagem anônima (projeção sem coordenadas, `fromMyGroups` ignorado), regra de token (R4), rate limit por IP só para anônimo, `search-location` anônimo | R1, R2, R3, R4, R5, R6, R10, R15 (parte API) | xUnit com Postgres real: `MatchListingAnonymousTests` (200 sem token, conjunto exato de 16 chaves no JSON bruto, sem `latitude`/`longitude`/`organizerId`/`address`/`description`; `fromMyGroups=true` igual a sem o parâmetro; logado idêntico a hoje, com coordenadas; token expirado e token malformado = 401; `429` do mesmo IP após N; logado sem `429` desta política) e `SearchLocationAnonymousTests` (200, `401` com token expirado, `429`); testes de `403 email-not-verified` no caminho manual e de token malformado/não-Bearer (`401`); `429` por IP distinto via `X-Forwarded-For` e token inválido contando na cota anônima (factory dedicada com `UseSetting("RateLimiting:PublicMatchList:PermitLimit", "2")`, no padrão `PreviewLimitFactory`); nenhum teste antigo de listagem/`search-location` esperava `401` sem token (nada a ajustar); `dotnet format`, `dotnet build`, `dotnet test` | concluída. Evidência: xUnit `MatchListingAnonymousTests` + `SearchLocationAnonymousTests` (18 testes) verdes, rodados em `Release` no banco dedicado `fecha11_test0031` (o `Debug` estava bloqueado pelo `Fecha11.Api.exe` do desenvolvedor) |
| 2 | Front-end: rota pública, página para anônimo (lista, convite no lugar do mapa, sem "minha turma", `429`, estados), `noindex`, "Explorar" na navegação do anônimo, atualização dos testes da 0030 | R7, R8, R9, R11, R12, R14, R15 (UI) | Front (`explorar/page.tsx`): carregamento e GPS esperam só `auth.status !== "loading"` (~L436); remover o redirect (~L522-536); guarda "Carregando…" só em `loading` (~L874-880); não montar `<MatchMap>` para anônimo e mostrar o convite (~L1018-1044); estado de `429` na lista (~L351-368); esconder o link "Minhas partidas" do conteúdo para anônimo (~L895-901); tipo do item com `latitude`/`longitude` opcionais; logado cuja renovação falha recebe o 401 e fica `null`: tratar como anônimo e refazer sem token uma vez. Vitest: `explorar.test.tsx` (caso 8 reescrito: anônimo vê a lista e chama a API sem token), `explorar-map.test.tsx`, `proxy-protected-routes.test.ts`, `app-nav.test.tsx`, `page.test.tsx`; Playwright: `match-listing.spec.ts` (o teste "visitante sem sessão em /explorar é redirecionado" vira "visitante vê a lista"), `global-navigation.spec.ts` (anônimo agora tem Explorar), `interactive-map.spec.ts:240-250` reescrito (convite → login → volta ao mapa), `global-navigation.spec.ts` (linhas ~207-215, 479, 487-495), `proxy-protected-routes.test.ts` (remover o bloco `keepMapView`; afirmar `/explorar` fora de `PROTECTED_ROUTE_PREFIXES` e do `matcher`), novo `public-explore.spec.ts` (anônimo na lista, filtros, mapa com convite, clique leva ao login e volta ao detalhe, sem chave de coordenada na resposta de rede; o `429` com mensagem via `page.route` com stub, o `429` real fica no xUnit) | concluída. Evidência: Vitest 67 arquivos/958 testes verdes (após a revisão do Advisor); xUnit `AnonymousTests` 22/22 e `Matches` 562/562; `npm run lint` e `tsc` exit 0; `npm run build` exit 0; Playwright com a API nova na 5048 (`E2E_API_PORT`) e cópia do front na 3001: `public-explore` 8/8; `match-listing` + `interactive-map` verdes na 1ª rodada (11 passaram; 1 teste do `public-explore` foi corrigido depois); `global-navigation` 27/27 na rodada isolada; após a revisão do Advisor (`markAnonymous`, `Vary`, 429 em "carregar mais"): `public-explore` 8/8, `match-listing` 2/2, `interactive-map` 4/4, `global-navigation` 26/27 e o teste que falhou (`:570`, Sair em `/partidas/criar`, `nav-top-logout` não visível) passou 4/4 na repetição (intermitente, causa não provada). Limite conhecido: o TestServer entrega `Authorization:` vazio como ausente, então "cabeçalho vazio = 401" não é provável no xUnit (exigiria Kestrel real); o controller usa `ContainsKey`. Ressalvas em `.docs/QA.md` ("Testes da spec 0031") |
| 3 | Documentação e fechamento: `BUSINESS.md` (exceção à regra 1), `SECURITY.md` (linhas 50, 59 e a tabela ~191: exceção pública deixa de ser única; trilateração aceita "porque exige conta" deixa de valer; spoofing de `X-Forwarded-For`), `API.md` (linha 63 "todos autenticados", seção de listagem, `search-location`), `INFRASTRUCTURE.md` (nova chave), `DESIGN.md` (linhas ~53-55 "anônimo não tem Explorar"), `QA.md` (linhas ~321 e ~361), `TESTING.md`, nota na ADR 0034, ADR 0035, status da spec e do plano | R13 | revisão dos docs; gates finais | concluída. Evidência: docs de R13 atualizados (`BUSINESS`, `SECURITY`, `API`, `INFRASTRUCTURE`, `DESIGN`, `QA`, `TESTING`), ADR 0035 `proposto`, nota na ADR 0034, spec `concluída` |

## Arquivos previstos

- `src/Modules/Matches/Presentation/Controllers/MatchesController.cs` — `[AllowAnonymous]`, checagem de token, projeção anônima, atributo de rate limit
- `src/Modules/Matches/Infrastructure/RateLimiterPolicyNames.cs` — novo nome da policy
- `src/Api/Program.cs` — policy `PublicMatchList` e chave
- `src/Api/appsettings.Development.json` — sobrescrita de desenvolvimento
- `src/Tests/Fecha11.Api.Tests/Matches/*` — testes novos e ajustes
- `web/proxy.ts`, `web/app/explorar/page.tsx`, `web/app/explorar/layout.tsx` (novo), `web/lib/nav-items.ts`
- `web/tests/*`, `web/e2e/*`
- `.docs/BUSINESS.md`, `.docs/SECURITY.md`, `.docs/API.md`, `.docs/INFRASTRUCTURE.md`, `.docs/QA.md`, `.docs/TESTING.md`, `.adrs/0035-*.md`, `.specs/*`, `.plans/*`

## Testes

- **Unitário (front):** Vitest.
- **Integração (back):** xUnit com Postgres real, banco de teste vazio e dedicado (nunca `fecha11_dev`; ver `QA.md`, `FECHA11_TEST_DB_CONNECTION`).
- **E2E:** Playwright (regra fixa); cuidado com o limite de login em dev (100/min) e sem `--repeat-each`.
- **Manual:** janela anônima em `/explorar` (lista, filtros, GPS, endereço, mapa com convite, clique leva ao login e volta), em 390×844 e 1280×800.

## Riscos e rollback

- **Risco (pergunta aberta, não bloqueante):** com `ForwardLimit=2` e `KnownProxies` vazio, quem chama o Render direto pode forjar `X-Forwarded-For` e burlar o limite por IP (raspagem, trilateração e custo do Geocoding): validar a topologia Vercel/Render ou restringir a origem; registrar em `SECURITY.md` e na ADR 0035.
- **Risco:** trilateração anônima (mitigação parcial, documentada); raspagem (limite por IP, sem coordenadas); custo do Geocoding (limite por IP, teto no Google Cloud); IP errado atrás de Vercel/Render (`ForwardedHeaders`); token expirado tratado como anônimo (R4 + teste).
- **Rollback:** reverter o commit e redeploy; sem migration. A variável de limite é opcional (tem padrão).

## Critério de pronto

- [x] R1–R15 atendidos, com evidência por fatia.
- [x] Gates de `QA.md` (1–6 e 8 aplicáveis) executados, com a saída real (ressalvas abaixo).
- [x] Docs de R13 e ADR 0035 aceito.
- [x] Commit e push por `commit-and-push`, sem atribuição de IA; PR aberto e mesclado.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
| -------- | ------- | ----------- | ----------- |
| Mesclar a 0030 antes da 0031 (PR #42) ou revisar encadeado | Ordem de merge | Não | Bruno |
| Teto de gasto/cota diária da Geocoding API no Google Cloud (P-4) | Custo | Não | Bruno |
| Aceite da ADR 0035 | Documentação | Não | Bruno (aceito em 2026-12-18) |
| Validar a topologia Vercel/Render ou restringir a origem do Render: `X-Forwarded-For` forjável burla o limite por IP (`ForwardLimit=2`, `KnownProxies` vazio) | Raspagem, trilateração e custo do Geocoding | Não | Bruno |

## Ressalvas da verificação (2026-12-13)

- **E2E em portas alternativas:** o ambiente local tinha a API antiga na 5047 e o `next dev` na 3000; o `playwright.config.ts` ganhou `E2E_API_PORT` (padrão 5047) e a rodada usou o front na 3001 e a API nova na 5048.
- **Specs que falham na etapa `confirmar-email`** ("O link de verificação é inválido ou expirou"): `register`, `login:76`, `password-recovery:83` (também na `main` limpa) e, nesta rodada, `match-post-auth-redirect:171` e `profile-preferences:96`, mesmo com `--workers=1`; mesma assinatura, **não verificado isoladamente na `main`**.
- **`global-navigation`:** uma rodada teve 5 falhas logo após a de `public-explore` e passou 27/27 em seguida; causa não provada (suspeita: limite de login de 100/min por IP em dev).
- **`429` real:** só provado no xUnit; no E2E é stub via `page.route`.
- **xUnit em `Release`** no banco `fecha11_test0031` (`Debug` bloqueado pelo `Fecha11.Api.exe` do desenvolvedor).

## Pendência manual

Janela anônima em `/explorar`, em 390×844 e 1280×800: lista, filtros, GPS, endereço digitado, convite no lugar do mapa, clique numa partida leva ao login e volta ao detalhe, navegação (Explorar, Entrar, Criar conta). Pendente de Bruno, junto do aceite da ADR 0035 e do teto de gasto da Geocoding API.
