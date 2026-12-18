# 0035 — Explorar público sem conta: listagem anônima sem coordenadas, com limite por IP

- **Status:** aceito (Bruno Silva, 2026-12-18)
- **Data:** 2026-12-13

## Contexto

Pela regra de negócio 1 (`BUSINESS.md`), só quem tem e-mail verificado acessava as funcionalidades principais. Na prática o visitante precisava criar conta e confirmar o e-mail só para descobrir se havia partida perto dele: `/explorar` era rota protegida em `web/proxy.ts`, `GET /api/v1/matches` e `POST /api/v1/matches/search-location` exigiam a policy `EmailVerified`, e a página redirecionava o anônimo ao login. O único precedente de exceção pública era o preview anônimo da spec `0009` (ADR 0012), com 4 campos e rate limit por IP.

A listagem devolve, por item, `latitude`/`longitude` aproximadas a 2 casas (ADR 0022) e `distanceKm` com 1 casa. A trilateração por `distanceKm` já era um risco residual aceito, mas "porque exige conta com e-mail verificado" (`SECURITY.md`); a busca de endereço chama a Geocoding API do Google (paga); e o back usa `ForwardLimit=2` com `KnownProxies` vazio atrás de Vercel/Render.

## Decisão

Tornar a **listagem de partidas pública**, mantendo todo o resto atrás de conta: `GET /api/v1/matches` e `POST /api/v1/matches/search-location` ganham `[AllowAnonymous]` (o `[Authorize]` da classe continua). O anônimo recebe um tipo de resposta próprio (`PublicListMatchesResponse`/`PublicMatchListItemResponse`) com 16 chaves por item, **sem `latitude` e `longitude`** (o mapa não existe para ele; no lugar, um convite a entrar), com `fromMyGroups` ignorado e `distanceKm` igual ao do logado. Regras: sem cabeçalho `Authorization` é anônimo; cabeçalho com token inválido/expirado é `401` (nunca anônimo); token válido sem e-mail verificado é `403`. A policy de rate limit `PublicMatchList` (`RateLimiting:PublicMatchList:PermitLimit`, padrão 60/min) conta **por IP só requisições sem identidade**; o logado não é limitado. A resposta leva `Cache-Control: no-store` e `Vary: Authorization`. No front, `/explorar` sai do `proxy.ts`, leva `noindex`, e a navegação do anônimo ganha Explorar (ordem Explorar, Entrar, Criar conta); clicar numa partida leva ao login e volta ao detalhe, que segue protegido.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
| ----------- | ---- | ------- | ----------- |
| Manter a exigência de conta | Sem mudança de regra; sem novo risco de privacidade | O visitante só descobre o valor do produto depois de se cadastrar | Decisão de Bruno de abrir o funil |
| Expor `latitude`/`longitude` ao anônimo (mesma resposta do logado) | Um só contrato; mapa público | Pin a ~1 km do local para qualquer pessoa, sem conta nem rastro; facilita raspagem | Decisão de Bruno: sem coordenadas para anônimo |
| Mapa público (com pins) | Experiência igual à do logado | Depende das coordenadas; carga de tiles e raspagem | Consequência da decisão anterior; vira convite a entrar |
| Detalhe público da partida | Mais conteúdo no funil; SEO | Expõe descrição, organizador, nível, preço; muda o modelo de privacidade da spec 0009 | Fora do escopo; o preview da 0009 não muda |
| Só listagem, sem busca por endereço/GPS para anônimo | Sem custo de geocoding e sem risco de trilateração por busca | A listagem sem distância perde o valor principal ("perto de mim") | Decisão de Bruno: GPS e endereço permitidos, com limite por IP |

## Consequências

- Positivas: o visitante vê partidas reais antes de criar conta; o clique na partida vira o login com retorno ao detalhe; sem migration, sem dado pessoal novo (a localização fica só na query, não é persistida nem logada); o contrato do logado não muda.
- Negativas: **segunda exceção pública** e exceção à regra 1 de `BUSINESS.md`; a trilateração por `distanceKm` + busca por localização deixa de exigir conta (mitigação parcial: limite por IP e ausência de coordenadas); a listagem fica sujeita a raspagem leve (60/min por IP, ajustável); o `search-location` anônimo expõe a cota paga do Geocoding ao público, só contida pelo limite `LocationSearch` por IP; usuários atrás de CGNAT dividem a cota anônima.
- Impacto em código, operação e time: back (`MatchesController`, `Program.cs`, `RateLimiterPolicyNames`, `appsettings.Development.json`), front (`proxy.ts`, `app/explorar/*`, `lib/nav-items.ts`), nova chave de configuração opcional (`RateLimiting:PublicMatchList:PermitLimit`); rollback por reverter o commit, sem migration. Docs atualizados: `BUSINESS.md`, `SECURITY.md`, `API.md`, `INFRASTRUCTURE.md`, `DESIGN.md`, `QA.md`, `TESTING.md`; a ADR 0034 ganha nota de consequência.

## Riscos

- **`X-Forwarded-For` forjável (pergunta aberta, não bloqueante):** com `ForwardLimit=2` e `KnownProxies` vazio, quem chama o Render direto pode forjar o cabeçalho e burlar o limite por IP da listagem e do `search-location` (raspagem, trilateração e custo da Geocoding). Mitigação a decidir por Bruno: validar a topologia Vercel/Render ou restringir a origem; definir o teto de gasto/cota diária da Geocoding API no Google Cloud (item manual).
- **Trilateração sem conta:** aceita por Bruno no nível já documentado (`distanceKm` com 1 casa, igual ao logado); não eliminada.
- **Aceite:** esta ADR só passa a `aceito` com a decisão explícita de Bruno.
