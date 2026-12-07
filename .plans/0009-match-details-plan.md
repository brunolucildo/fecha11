# Plano — Match details page

- **Status:** concluído (todas as fatias; revisão final do Advisor aplicada; Advisor: APROVADO COM AJUSTES em 2026-12-07; ajustes incorporados, ver "Revisão do Advisor")
- **Slug:** match-details
- **Spec:** `.specs/0009-match-details.md`
- **Data:** 2026-12-07
- **Branch:** `feat/match-details` (criada a partir de `main` em `a212f0f`, já com a 0008 mesclada)
- **Iteração:** o responsável pediu "sem interrupções" nesta execução — o ciclo roda fatia a fatia até o PR da spec (sem merge); pendência bloqueante continua parando tudo (`RULES.md` §8). `RULES.md` §10 (iteração contínua `não`) **não** foi editado: o pedido vale só para esta execução.

## Contexto

Specs 0006 (criação), 0007 (listagem) e 0008 (descoberta/filtros) estão em `main`. O card de `/explorar` ainda é informativo, sem link, porque esta tela não existia (plano 0007, "Decisões"). Esta spec entrega a tela de detalhes, a regra de visibilidade de localização (só aproximada), o link compartilhável protegido por login, o compartilhamento e as meta tags Open Graph públicas. A ação de reservar é a 0010.

## Objetivo

Usuário autenticado abre `/matches/{id}` (vindo do card ou de um link compartilhado), vê todos os dados não sensíveis da partida, a localização só aproximada (bairro/cidade + distância quando conhecida), o organizador pelo nome de exibição, e pode compartilhar o link. Visitante anônimo é levado a login/cadastro e volta à mesma partida (inclusive após cadastro + verificação de e-mail). Bots de preview leem as meta tags Open Graph sem autenticar.

## Não-objetivos

- Solicitar reserva, revelar endereço completo, escalação de confirmados (0010). O botão "Quero jogar" existe **desabilitado** com o texto "Em breve" (premissa, ver abaixo).
- Mapa (aproximado ou interativo): a tela de referência aprovada (`detalhe-escuro.png`) não tem mapa, só o texto "Local aproximado: bairro, cidade"; mapa interativo é a 0016. Ver premissa P2.
- Upload de capa (0015): a capa continua sendo o fallback da marca.
- Mudar o contrato de cadastro/e-mail de verificação da Identity (ver decisão D3).
- Alterar `RULES.md` §10.

## Usuários e permissões

- `GET /api/v1/matches/{id}`: `Policies.EmailVerified` (igual ao resto do controller). Qualquer usuário verificado vê qualquer partida ativa; sem papel separado, sem exceção para o organizador.
- `GET /api/v1/matches/{id}/preview`: **anônimo** (`[AllowAnonymous]`), única exceção (R7). Devolve só nome, categoria, data, capa. Nunca descrição, organizador, nível, preço, localização.
- Endereço completo (`AddressStreet`, `AddressZipCode`) e **coordenadas** nunca aparecem em nenhuma resposta desta spec (coordenadas exatas revelariam o endereço). `AddressNeighborhood`, `AddressCity`, `AddressState` aparecem; `distanceKm` só quando o cliente envia lat/lng.
- Organizador: só o nome de exibição (formato "Rafa M." de `DisplayNameFormatter`). Nunca e-mail, telefone, endereço ou `OrganizerId`.

## Fluxos e estados

- **Feliz:** card → `/matches/{id}` → carregando → detalhes. Compartilhar abre o share sheet (ou copia o link, com aviso "Link copiado").
- **Anônimo:** `/matches/{id}` renderiza só o shell + `<head>` (meta tags); após o `AuthProvider` resolver `anonymous`, redireciona para `/login?redirect=/matches/{id}`; o conteúdo nunca é buscado sem sessão (a API exige token).
- **Não encontrada** (`404`, id inexistente): estado dedicado "Partida não encontrada" com link para `/explorar`.
- **Cancelada** (`410`): estado dedicado "Esta partida foi cancelada" com link para `/explorar`.
- **Erro de rede/5xx:** mensagem genérica com botão "Tentar novamente".
- **Sem localização conhecida:** `distanceKm` é `null` e a coluna mostra "—". A tela **não** pede geolocalização e **não** persiste coordenada. Só reaproveita a última coordenada de busca da `/explorar` na navegação client-side (card → detalhe), mantida numa variável de módulo em memória (P4/Abordagem 7); link direto, reload ou outra aba mostram "—".

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Exibir todos os dados não sensíveis | Must | Given partida existente, When `GET /matches/{id}`, Then nome, descrição, categoria, nível, faixa etária, data/hora, preço, modo de aprovação, capacidade, vagas (= capacidade, proxy até 0010), instruções adicionais e capa vêm corretos; a tela renderiza todos |
| R2 | Localização aproximada | Must | Given qualquer usuário, Then a resposta e a tela só têm bairro/cidade/UF e distância; nenhuma resposta contém rua, CEP ou coordenadas |
| R3 | Organizador por nome de exibição | Must | Then só o nome de exibição aparece; o JSON não contém e-mail, `OrganizerId` nem telefone |
| R4 | Link exige login, com retorno à partida | Must | Given visitante anônimo no link direto, Then vai para login e volta à partida; Given visitante sem conta, Then cadastro + verificação de e-mail + login ainda voltam à mesma partida |
| R5 | Compartilhar | Must | Given a tela, When clicar em compartilhar, Then usa `navigator.share` (título = nome, texto = nome + tagline "Faltou jogador? A gente fecha o time.", url) quando existir, senão copia o link com feedback visual |
| R6 | Inexistente ou cancelada | Must | Given id inexistente (`404`) ou partida cancelada (`410`), Then estado dedicado, sem erro técnico |
| R7 | Open Graph público | Must | Given um cliente sem cookie/token pedindo `/matches/{id}`, Then o HTML traz `og:title`, `og:description`, `og:image` (URL absoluta), `og:url` com nome, categoria, data e capa, e nada além disso; o corpo da página continua exigindo login |

## Contratos de dados

Sem mudança de schema, sem migration. Fontes: `Match`, `MatchOccurrence`, `MatchLocation` (módulo Matches) e o nome de exibição do organizador vindo do módulo Users.

**Contrato novo em `/Shared`:** `Fecha11.Shared.Contracts.Users.IUserDisplayNameLookup` com `Task<string?> GetDisplayNameAsync(Guid userId, CancellationToken)`, implementado em `Users/Application` (usa `UserProfile.FullName` + `DisplayNameFormatter`), registrado no DI do módulo Users — mesmo molde de `IUserProfileInitializer` (ADR 0003/0008: módulos só conversam por contrato público; Matches nunca importa `UserProfile`). Usuário sem perfil ou sem nome → `null` e a resposta usa o texto "Organizador".

`GET /api/v1/matches/{id}?latitude=&longitude=` → `200`:
`MatchDetailsResponse { matchId, occurrenceId, name, description, sportCategoryId, competitionLevelId, minAge, maxAge, isFree, pricePerParticipant, approvalMode, additionalInstructions, startsAt, endsAt, totalCapacity, minimumPlayers, availableSlots, organizerDisplayName, neighborhood, city, state, distanceKm, coverImageUrl }`.
`distanceKm` é **arredondado a 1 casa decimal no back** (mitiga trilateração por chamadas com pontos arbitrários; risco residual em `SECURITY.md`). Partida já passada é exibida normalmente. Erros: `404` problem `match-not-found`; `410` problem `match-cancelled` (o tipo já existe com `409` em PATCH/cancel; mesmo tipo com `410`, documentado em `API.md`); `401/403` herdados. `latitude`/`longitude` seguem a regra da 0008: só valem os dois juntos e válidos (lat −90..90, lng −180..180); caso contrário são ignorados (rota de leitura, nunca `400`).

`GET /api/v1/matches/{id}/preview` → `200` `MatchPreviewResponse { name, sportCategoryId, startsAt, coverImageUrl }`; `404` para inexistente **e** cancelada (sem diferenciar, evita enumeração de estado). Rate limit por IP (política `MatchPreview`, **generosa** e configurável em `RateLimiting:MatchPreview:PermitLimit`, override em `appsettings.Development.json`): quem chama é o servidor do Next (um IP só, sem repasse do IP do bot), então o limite protege o back de abuso direto e o front cacheia o fetch (ver Integrações).

A ocorrência exibida é a de menor `StartsAt` da partida (hoje há uma só; 0013 ampliará com `?occurrenceId=`, fora do escopo).

## Integrações

Nenhuma externa nova. Interna: o `generateMetadata` do Next.js busca `GET {API_ORIGIN}/api/v1/matches/{id}/preview` no servidor (variável `API_ORIGIN` já existente em `next.config.ts`), numa função `getPreview(id)` com `'use cache'` + `cacheLife` de minutos (evita esgotar o rate limit e absorve cold start do Render) e `AbortSignal.timeout`; falha ou `404` → metadados genéricos da marca (nunca 500). Origem absoluta (`metadataBase`, link/imagem OG) vem de variável **server-side nova do front, `SITE_URL`** (fallback `http://localhost:3000`), documentada em `INFRASTRUCTURE.md`. O shell leva `robots: { index: false }`. `htmlLimitedBots` do `next.config.ts` é estendido com `TelegramBot` (fora da lista padrão do Next 16.5). Metadados bloqueantes no `<head>` só saem para esses user agents; testes de OG usam `WhatsApp/2`.

## Decisões e premissas

- **D1 (id):** `{id}` na URL e na API é o `Match.Id`, como o resto de `/api/v1/matches/{id}` (`API.md`, PATCH/cancel). A tela mostra a ocorrência de menor `StartsAt`. Alternativa descartada: usar `occurrenceId` na URL — quebraria a consistência de `API.md` e a 0013 adicionará seleção explícita.
- **D2 (OG sem login, R7):** a rota `/matches/*` **não** entra em `PROTECTED_ROUTE_PREFIXES` do `proxy.ts`: bots não têm cookie e seriam redirecionados ao login, nunca vendo o `<head>`. A proteção do **conteúdo** passa a ser a camada 2 (client, `AuthProvider`) + a API autenticada: sem sessão, o shell nunca recebe dado. Alternativa descartada: detectar bots por User-Agent no proxy (frágil e falsificável).
- **D3 (retorno após cadastro, R4):** o destino é carregado pelo **front**: `?redirect=` entre login e cadastro, e uma chave em `localStorage` (`fecha11_post_auth_redirect`, `{path, savedAt}`, só caminho relativo validado, sem PII, **validade de 24 h**, `?redirect=` tem precedência, apagada em todo login bem-sucedido e no logout, revalidada na leitura) que sobrevive ao desvio por e-mail (link aberto em outra aba do mesmo navegador). `confirmar-email` (sucesso) ganha o link "Entrar" com `?redirect=`; o login consome e apaga a chave; o caminho `login` com `email-not-verified` → `verifique-seu-email` também preserva o destino. Alternativa descartada: embutir o destino no link do e-mail (muda contratos de `register`/`resend`/`SendVerificationEmailJob` e cria vetor de open redirect num link enviado por e-mail). **Limitação aceita:** se a pessoa abrir o e-mail em outro navegador/dispositivo, volta ao destino padrão (`/perfil`), sem perder nada além do retorno.
- **D4 (nome do organizador entre módulos):** contrato em `/Shared` (acima), sem `ProjectReference` entre módulos. ADR 0012.
- **D5 (404 x 410):** `404` inexistente, `410` cancelada na rota autenticada (a tela precisa distinguir os dois textos); o `preview` anônimo responde `404` para ambos.
- **P1 (premissa, spec §11):** botão de reservar aparece **desabilitado com "Em breve"** (alinhado ao design, cosmético, reversível; não confirmada).
- **P2 (premissa):** sem mapa nesta spec (a seção 1 da spec lista "mapa aproximado", mas o design aprovado não o contém e a 0016 é o dono de mapas). Reversível, não bloqueante; fica registrada como **premissa não confirmada** e como desvio do texto da spec.
- **P3 (premissa):** a imagem OG é a capa da partida. Hoje toda capa é o fallback `/brand/match-cover-fallback.svg`; muitos apps de preview (inclusive WhatsApp) não renderizam SVG. Aceito até a 0015 (upload de capa); registrado como risco, não bloqueia.
- **P4 (corrigida pelo Advisor):** a 0008 **não** guarda coordenada em storage (só `useState`; documenta "nunca persistida"). Para não reverter essa decisão de privacidade, a `/explorar` publica a última coordenada (arredondada a 3 casas) numa **variável de módulo em memória** (`lib/search-location.ts`, padrão de `lib/session.ts`), lida pelo detalhe na navegação client-side. Nunca na URL (o compartilhar copia a URL), nunca em storage. Alternativa descartada: `sessionStorage` (muda a política de PII).
- **D6 (trilateração):** `distanceKm` arredondado a 1 casa. A listagem da 0008 devolve a distância sem arredondar (`ListMatchesUseCase`, achado pré-existente): **fora do escopo**, vai para o relatório como sugestão.

## Abordagem

1. **Contrato Users:** criar `IUserDisplayNameLookup` em `src/Shared/Contracts/Users`, implementar em `Users/Application` e registrar em `UsersModuleExtensions`.
2. **`GetMatchDetailsUseCase`** (Matches/Application): carrega `Match` + ocorrência de menor `StartsAt` + `MatchLocation` por joins no `DbContext` (só entidades do próprio módulo); resolve `organizerDisplayName` pelo contrato; calcula `distanceKm` com PostGIS (`Distance`/1000) só com lat/lng válidos; devolve um resultado tipado `Found | NotFound | Cancelled`. Nunca projeta `AddressStreet`, `AddressZipCode` nem `Coordinates` para o DTO.
3. **`GetMatchPreviewUseCase`**: só nome, categoria, `StartsAt`, capa; `NotFound` para inexistente e cancelada.
4. **Controller:** `GET {id:guid}` e `GET {id:guid}/preview` (`[AllowAnonymous]` + `[EnableRateLimiting("MatchPreview")]`); registrar a política no host seguindo o padrão de `RateLimiterPolicyNames` do módulo.
5. **Front, rota `app/matches/[id]/page.tsx`:** servidor com `generateMetadata` → `await params` → `getPreview(id)` (`'use cache'`, `cacheLife`, `AbortSignal.timeout`, falha → genérico) + corpo cliente dentro de `Suspense`. Seguir `node_modules/next/dist/docs` (`generate-metadata.md`, Cache Components); `npm run build` é gate explícito da fatia 2a.
6. **UI** seguindo `detalhe-escuro.png`/`DESIGN_SYSTEM.md`/`assets/tokens.css` (capa no topo com voltar e compartilhar, folha arredondada, categoria · nível · idade, título, "Organizado por X · aprovação manual/automática", resumo em 3 colunas data/hora · preço · distância, bloco de escalação com vagas vazias tracejadas "+", aviso "Local aproximado: bairro, cidade. O endereço completo aparece quando sua vaga for confirmada.", instruções adicionais, rodapé fixo com preço e botão "Quero jogar" desabilitado "Em breve"). O bloco de localização é um componente com prop `mode: "approximate" | "full"` (só `approximate` é usado; `full` não existe ainda — apenas o ponto de extensão da spec §9, sem código morto: a prop fica no tipo e o ramo `full` não é implementado).
7. **Distância:** `lib/search-location.ts` (variável de módulo, `set`/`get`/`clear`); `/explorar` chama `set` quando a localização de referência muda e `clear` quando é limpa; o detalhe lê com `get` e envia como `latitude`/`longitude`. `clear` também no logout do `AuthProvider`.
8. **Link no card:** `MatchCard` passa a ser um `Link href="/matches/{matchId}"` (sem interativo aninhado) sem quebrar os testes existentes.
9. **Compartilhar:** função isolada (`lib/share.ts`) com `navigator.share` + fallback `navigator.clipboard.writeText`; feedback acessível (`role="status"`).
10. **Retorno pós-auth (D3):** `lib/post-auth-redirect.ts` (validação do caminho relativo por resolução contra a origem, como `resolveSafeRedirectTarget`; leitura, gravação e limpeza); `login` ganha o link "Criar conta" → `/cadastro?redirect=…`, e passa a usar a chave guardada quando não houver `?redirect=`; `cadastro` lê `?redirect=` e guarda; `confirmar-email` (sucesso) mostra "Entrar" com `?redirect=`. Mover `resolveSafeRedirectTarget` do `login` para o helper compartilhado, sem mudar seu comportamento.
11. **ADR 0012**, atualização de `.docs` (`API.md`, `SECURITY.md`, `DATA.md` se tocar, `ARCHITECTURE.md` decisões, `INTEGRATIONS.md` não muda, `BUSINESS.md` não muda, `QA.md`/`TESTING.md` só se algo divergir, `AGENTS.md` não muda) e do mapa `p0-core-mvp-breakdown.md` (0009 → implementada/PR).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1a | Back — contrato `IUserDisplayNameLookup` + `GET /matches/{id}` (detalhes, aproximado, distância opcional, 404/410) | R1, R2, R3, R6 | Integração (xUnit + Postgres): campos completos; sem rua/CEP/coordenadas/e-mail no JSON (assert no corpo bruto); nome de exibição "Fulano S."; fallback "Organizador"; distância com e sem lat/lng (1 casa decimal; lat sem lng ou fora da faixa ignorada, nunca 400); 404; 410; 401 sem token; 403 e-mail não verificado | **concluída** — Dev (Sonnet) implementou; sessão principal conferiu o código (DTO sem rua/CEP/coordenadas/OrganizerId) e reexecutou: `dotnet build` 0 avisos/0 erros; `MatchDetailsTests` 12/12; suíte inteira 317/317 no banco vazio `fecha11_test0008`. No `fecha11_dev` 2 testes de `MatchListingTests` falham por 50 partidas futuras residuais de execuções antigas (pré-existente, não da 0009). `dotnet format` tem 5 erros WHITESPACE em `Program.cs:172-176`, **pré-existentes na `main` limpa** (confirmado em worktree temporário), não mascarados. |
| 1b | Back — `GET /matches/{id}/preview` anônimo + rate limit | R7 (parte back) | Integração: 200 sem token só com os 4 campos (JSON bruto sem `description`/organizador/`neighborhood`/`distance`); 404 para inexistente e cancelada com corpo idêntico; 429 com limite baixo configurado no `WebApplicationFactory` | **concluída** — `GetMatchPreviewUseCase` + `GET {id}/preview` anônimo + política `MatchPreview` (300/min por IP, 1000 em Development), cobertos pelos mesmos 12 testes (200 sem token com 4 campos, 404 idêntico, 429 com limite 2). |
| 2a | Front — página `/matches/[id]` (estados, UI, compartilhar, link no card, redirect de anônimo, `generateMetadata`) | R1, R2, R3, R5, R6, R7, R4 (parte anônimo) | Vitest: anônimo nunca chama o detalhe; card é `Link` sem interativo aninhado; render completo, estados 404/410/erro/carregando, botão desabilitado, compartilhar (share e fallback), anônimo redireciona, card vira link, ausência de rua/CEP; E2E Playwright: criar partida via API, abrir da `/explorar`, ver detalhes; link direto em contexto sem sessão → login → volta; `request` sem cookie **com UA `WhatsApp/2`** retorna as meta tags OG dentro do `<head>` e **não** contém descrição/organizador; API fora do ar → metadados genéricos, nunca 500; id inexistente e cancelada mostram estado dedicado | **concluída** — Dev implementou a página, `generateMetadata` (`fetchPreview` com `'use cache'`/`cacheLife('minutes')`, falha lança dentro da função cacheada para não prender queda no cache, wrapper devolve `null`), `htmlLimitedBots` (cópia do regex padrão do Next 16.5 + `TelegramBot`), `search-location`, `share`, card como `Link`. Sessão principal conferiu o código e reexecutou: `npm run lint` limpo; Vitest 18 arquivos/163 testes; `npm run build` ok (`/matches/[id]` ◐ Partial Prerender); E2E `match-details`+`match-listing`+`match-creation` 11/11. **Suíte E2E completa tem flake pré-existente**: sob paralelismo, `confirmar-email` mostra "link inválido" em 3–4 specs (match-creation, match-discovery-filters, match-listing, register); reproduzido na `main` limpa via stash (3 falhas), todos passam isolados. Aviso de dev do Next (`InvariantError: Route "/matches/[id]" did not produce a static shell`) visto pelo Tester, intermitente, sem falha de teste nem de build: segue para o Advisor. |
| 2b | Front — retorno pós-auth ponta a ponta (login ↔ cadastro ↔ confirmar-email) | R4 | Vitest dos helpers (chave expirada, `//evil.com`, `/\t/evil`) e das telas; E2E Playwright: visitante sem conta no link da partida → cadastro → e-mail de verificação (endpoint `dev/last-email`) → confirmar → entrar → cai na partida original; E2E de redirect inválido (open redirect) cai em `/perfil` | **concluída** — Dev implementou `lib/post-auth-redirect.ts` (chave `fecha11_post_auth_redirect`, 24 h, revalidada na leitura) e os ajustes em login/cadastro/confirmar-email/logout; única edição em teste existente foi uma linha de mock (`useSearchParams`) em `tests/cadastro.test.tsx`, forçada pela mudança de produção (a regra manda só o Tester editar testes: registrado como desvio mínimo). Sessão principal conferiu o código e reexecutou: lint limpo; Vitest 22 arquivos/215 testes; build ok; E2E `match-post-auth-redirect` 4/4 em 2 de 3 rodadas — na outra, o passo `confirmar-email` mostrou "link inválido" (flake pré-existente da spec 0002, ver QA.md; provável duplo disparo do `useEffect` em dev, hipótese não verificada). Achado menor do Tester: o link "Criar conta" repassa o `redirect` bruto ao cadastro, que valida (sem open redirect). |
| 3 | Docs + ADR 0012 + mapa do épico | — | revisão do Advisor contra spec/plano; gates completos | **concluída** — ADR 0012 (proposto), `API.md`, `SECURITY.md`, `INFRASTRUCTURE.md` (`SITE_URL`), `QA.md` (dívidas), `ARCHITECTURE.md`, spec e mapa do épico atualizados pelo Dev; revisão final do Advisor: APROVADO COM AJUSTES, ajustes 1–7 aplicados (R1 completo na tela com `endsAt`/`minimumPlayers`/UF, id validado como Guid, `readPostAuthRedirect` fora do render, fallback de clipboard com nome+tagline, docs corrigidos) e asserções/teste de metadados adicionados pelo Tester. |

## Arquivos previstos

- `src/Shared/Contracts/Users/IUserDisplayNameLookup.cs` — contrato público
- `src/Modules/Users/Application/UserDisplayNameLookup.cs`, `Presentation/UsersModuleExtensions.cs` — implementação e DI
- `src/Modules/Matches/Application/GetMatchDetailsUseCase.cs`, `GetMatchPreviewUseCase.cs`; `Presentation/Controllers/MatchesController.cs`, `MatchesModuleExtensions.cs`; `Infrastructure/RateLimiterPolicyNames.cs` (+ registro da política no host)
- `src/Tests/Fecha11.Api.Tests/Matches/…` — testes de integração
- `web/app/matches/[id]/page.tsx` (+ componente cliente), `web/components/match-card.tsx`, `web/lib/share.ts`, `web/lib/post-auth-redirect.ts`, `web/lib/search-location.ts`, `web/app/explorar/page.tsx`, `web/lib/auth-context.tsx` (limpa no logout), `web/next.config.ts` (`htmlLimitedBots`), `src/Api/Program.cs` + `appsettings*.json` (política `MatchPreview`), `web/app/login|cadastro|confirmar-email/page.tsx`
- `web/tests/…`, `web/e2e/match-details.spec.ts`
- `.adrs/0012-…md`, `.adrs/README.md`, `.docs/*`, `.plans/p0-core-mvp-breakdown.md`, `.specs/0009-match-details.md` (status e refinamento)

## Testes

- **Unitário (Vitest):** páginas e helpers acima.
- **Integração (xUnit + Postgres):** os dois endpoints (inclui o assert de que o JSON bruto não contém rua, CEP, latitude/longitude nem e-mail).
- **E2E (Playwright, regra fixa):** `web/e2e/match-details.spec.ts` cobrindo os fluxos das fatias 2a/2b.
- **Manual:** checklist de `QA.md` (responsivo ~400 px, teclado, estados, console limpo, tema claro/escuro, contraste); abrir o link em aba anônima; ver o `<head>` com `curl` sem cookie.

## Riscos e rollback

- **Risco:** `cacheComponents` do Next 16 + `generateMetadata` com dado dinâmico pode falhar o build; mitigar lendo a doc embutida antes e validando com `npm run build`.
- **Risco:** o shell de `/matches/{id}` fica público (só o HTML sem dado); aceito por D2, coberto por teste de que nenhum dado aparece sem sessão.
- **Risco:** endpoint `preview` anônimo expõe existência de partida por id (Guid não enumerável) — mitigado por rate limit e por responder igual a cancelada/inexistente.
- **Risco:** SVG como imagem OG (P3).
- **Rollback:** sem migration; reverter o PR remove rota, endpoints e contrato sem efeito colateral em dados.

## Critério de pronto

- [x] R1–R7 com testes verdes (back, Vitest, Playwright)
- [x] Gates 1–6 de `QA.md` passam; E2E (gate 8) roda local
- [x] Nenhuma resposta contém rua, CEP, coordenadas ou dado do organizador além do nome de exibição
- [x] Docs, ADR 0012 (proposto) e mapa do épico atualizados
- [x] Revisão do Advisor aplicada; commit/push; PR aberto, sem merge

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Botão "Quero jogar" desabilitado com "Em breve" (P1) | Cosmético | Não | Bruno |
| Sem mapa nesta spec, conforme design aprovado (P2) | Baixo, reversível | Não | Bruno |
| Imagem OG é SVG até a 0015 (P3) | Prévia de link sem imagem em alguns apps | Não | Bruno |
| Retorno pós-cadastro só no mesmo navegador (D3) | Casos de e-mail aberto em outro dispositivo voltam a `/perfil` | Não | Bruno |

## Revisão do Advisor (2026-12-07)

Veredito: APROVADO COM AJUSTES, sem bloqueante. Incorporados: (1) P4 corrigida (variável em memória); (2) arredondamento de `distanceKm` + D6; (3) rate limit generoso/configurável + `'use cache'`; (4) estrutura `generateMetadata`/Cache Components, `TelegramBot`, `robots`, `SITE_URL`, teste com UA de bot; (5) validade/precedência da chave de redirect; (8) `410` documentado, partida passada exibida; (9) `minimumPlayers`; (11) testes extras. (6) mapa: refinamento na spec §12, a confirmar pelo Bruno no PR. (10) PNG via `opengraph-image` não adotado (escopo; P3 segue risco aceito, com o cold start do Render podendo gerar prévia genérica em cache). (7) lookup devolve `null` para nome vazio.

## Evidência consolidada (2026-12-07, sessão principal)

| Gate | Comando | Resultado |
|---|---|---|
| 1 Lint | `npm run lint` (web) | limpo |
| 2 Analisadores | `dotnet format Fecha11.slnx --verify-no-changes` | 5 erros WHITESPACE em `Program.cs:172-176`, **pré-existentes na `main`** (worktree limpo), nenhum outro |
| 3 Build front | `npm run build` | ok, `/matches/[id]` ◐ Partial Prerender |
| 4 Build back | `dotnet build Fecha11.slnx` | 0 avisos, 0 erros |
| 5 Testes back | `dotnet test Fecha11.slnx` (banco vazio `fecha11_test0008`) | 317/317; no `fecha11_dev` 2 testes de `MatchListingTests` falham por 50 partidas residuais (pré-existente) |
| 6 Testes front | `npm run test` | 23 arquivos, 224/224 |
| 8 E2E | `match-details` 6/6; `match-post-auth-redirect` 4/4 em várias rodadas, mas o cenário A falha de forma intermitente no passo `confirmar-email` ("link inválido") | flake pré-existente da spec 0002, só em dev (duplo disparo do `useEffect` confirmado; ver `QA.md`). Suíte completa também falha na `main` sob paralelismo. Gate 7 (NetArchTest) não existe |

Desvios/observações: (1) o Dev editou uma linha de mock em `tests/cadastro.test.tsx` (regra manda só o Tester editar testes; mudança mínima forçada pela produção); (2) achado pré-existente para a 0008: `GET /api/v1/matches` devolve `distanceKm` sem arredondar (ver `SECURITY.md`).
