# Plano — Interactive map

- **Status:** implementado (Fatias 1–4, 2026-12-12) — ADR 0022 aceito e provedor de tiles OpenFreeMap decidido (2026-12-12); aguardando só o checklist manual com tiles reais, executado pelo Bruno (confirmar termos/limites do OpenFreeMap), e o PR. Histórico: pronto para implementar (Fatias 1–4). **Tecnologia do mapa trocada em 2026-12-11 (ADR 0021): MapLibre GL JS + supercluster, sem chave** — esta troca foi aplicada ao plano depois da revisão do Advisor e **não foi revista por ele**. Advisor: **REPROVADO** na 1ª revisão (3 bloqueantes + 9 importantes), ajustes incorporados e conferidos contra o código; sem 2ª revisão. Pendência não bloqueante: confirmar provedor de tiles e estilo escuro (B4)
- **Slug:** interactive-map
- **Spec:** `.specs/0016-interactive-map.md`
- **Data:** 2026-12-11
- **Branch:** `feat/0016-interactive-map` (criada a partir da `main` em `8532afb`)

## Contexto

As specs 0007/0008 entregaram a listagem `GET /api/v1/matches` e a tela `/explorar` com localização (GPS ou busca manual), raio, filtros e ordenação. A 0016 acrescenta uma **visualização alternativa** dos mesmos resultados: pins num mapa do Google Maps, mini-card ao tocar e alternância lista ↔ mapa sem perder filtros (R1–R6 da spec).

Fatos verificados no código e nos documentos que mudam o desenho (não estavam na spec):

1. **A listagem não devolve coordenadas.** `MatchListItem` (`src/Modules/Matches/Application/ListMatchesUseCase.cs:74-86`) tem `distanceKm`, mas não latitude/longitude. O JSON HTTP não é esse record: é o `MatchListItemResponse` (`src/Modules/Matches/Presentation/Controllers/MatchesController.cs:1408`), montado em `ToResponse(MatchListItem)` (`:920`). Sem os campos nos dois não há pin (R1).
2. **`SECURITY.md:49` proíbe coordenadas em qualquer resposta**, e `API.md` repete a regra para detalhes/preview. O `BUSINESS.md` (mapa aproximado antes da aprovação) e o `SECURITY.md` pedem localização **aproximada**. Pin na coordenada exata viola um documento (B1, resolvida).
3. **Achado pré-existente (`SECURITY.md:57`, "Risco residual de trilateração"):** a listagem devolve `distanceKm` **sem arredondar** (`ListMatchesUseCase.cs:328`). Arredondar a 1 casa **alinha a listagem ao detalhe** (`GetMatchDetailsUseCase.cs:218`, decisão D6 da 0009); **não elimina** o risco residual (com 3 pontos de referência a trilateração a 0,1 km ainda localiza em dezenas de metros, mais fino que a célula de 2 casas). O texto dos documentos e do ADR deve dizer "risco residual mantido", nunca "fechado".
4. **Estado de `/explorar` é todo local** (`useState`/refs em `web/app/explorar/page.tsx`, 853 linhas): filtros, raio, ordenação e localização. A localização é PII em trânsito e **nunca** vai para URL nem storage (`lib/search-location.ts`, só memória). Não existe cabeçalho nem navegação global (`web/app/layout.tsx`; dívida em `QA.md`): cada tela monta o próprio cabeçalho. O redirecionamento do anônimo é fixo, `router.replace("/login?redirect=/explorar")` (`page.tsx:459`).
5. **`performSearch` usa refs compartilhados** (`abortControllerRef`/`requestIdRef`, `page.tsx:237-262`): cada chamada aborta a anterior e invalida a resposta anterior. Um carregador novo que reutilize esses refs quebraria a lista (e vice-versa).
6. **Não existe biblioteca de mapa no front.** Hoje só o back fala com o Google (`GOOGLE_MAPS_API_KEY`, geocodificação). **Decisão do Bruno (2026-12-11, ADR 0021):** o mapa do navegador usa MapLibre GL JS com tiles do OpenStreetMap, **sem chave**; o Google segue só no back-end.
7. **A premissa da spec §11 ("clustering nativo do SDK do Google Maps") não procedia:** o Maps JavaScript não tem clustering nativo. Com MapLibre o agrupamento é feito por dados com `supercluster` (B3, resolvida; a spec foi corrigida).
8. **A listagem é paginada** (máx. 50 por página). O mapa precisa de mais de uma página.
9. **Em `Development`/E2E o geocodificador é falso** (`FakeAddressGeocoder`, ponto fixo -23.5505, -46.6333) e **também atende a busca manual**: toda partida semeada cai na mesma coordenada **e** a localização do usuário é essa mesma coordenada (`distanceKm = 0`, centro do mapa sobre o pin agrupado). O E2E exercita, por acaso, o caso R4 (pins sobrepostos), mas não prova posições distintas nem raio.

## Objetivo

Usuário autenticado alterna em `/explorar` entre **Lista** e **Mapa**. No mapa vê as partidas dos mesmos filtros/raio/localização como pins (agrupados quando próximos), toca num pin e lê um mini-card (nome, categoria, horário, vagas) com link para `/matches/{id}`. Nenhuma coordenada exata de partida sai do back. Aplicar um filtro numa visão e trocar para a outra mantém o filtro.

## Não-objetivos

- Filtro, critério ou ordenação novos; nova rota de busca paralela; desenho de área de busca livre (spec §1/§8).
- Upload/seleção de imagem (0015), promoção automática da lista de espera, qualquer item P2.
- Coordenada exata para participante confirmado/organizador no mapa (o endereço completo continua só nos detalhes, 0010 R10).
- Persistir localização do usuário ou filtros em URL/storage (continua só em memória). Só a visão (`view`) vai para a URL.
- Mapa na tela de detalhes ou em "Minhas partidas"; navegação global (cabeçalho comum); persistir filtros entre navegações (dívida pré-existente: sair para os detalhes e voltar remonta `/explorar` com filtros padrão).
- Corrigir o estouro de `(page - 1) * pageSize` registrado em `QA.md` (dívida pré-existente).

## Usuários e permissões

- Mesmo acesso de `/explorar`: autenticado com e-mail verificado (`403 email-not-verified` no endpoint; redirecionamento a `/login` no cliente).
- O pin mostra só **coordenada aproximada**, nome, categoria, horário e vagas — o que a listagem já mostra. Nenhum dado de organizador ou de terceiros.
- **Não há chave de mapa**: nada de segredo ou chave pública de navegador no bundle. A segurança do mapa é de privacidade (provedor de tiles, abaixo), não de credencial.
- **Novo fluxo de dado para terceiro:** ao abrir o mapa, o navegador pede tiles ao **provedor de tiles** segundo a área visível e o zoom, revelando a ele a posição aproximada de visualização e o IP do usuário. Hoje nenhum serviço de mapa vê o usuário. Registrado em `SECURITY.md` e `INTEGRATIONS.md` (ADR 0021); a escolha do provedor exige termos de uso confirmados antes da produção (B4).

## Fluxos e estados

- **Caminho feliz:** `/explorar` → aplica filtros → alterna para **Mapa** → mapa enquadra o raio da busca (R5) → pins → toca um pin → mini-card → "Ver detalhes" leva a `/matches/{id}?occurrenceId=...`.
- **Pins sobrepostos (R4):** partidas com a **mesma coordenada aproximada** viram um único pin com contador; o mini-card lista todas. Pins próximos mas distintos formam cluster (zoom ao tocar) e se separam ao aproximar.
- **Vazio (R6):** mapa sem pins e a **mesma mensagem** de `/explorar` (`EMPTY_MESSAGE_WITH_LOCATION`/`WITHOUT_LOCATION`), não erro.
- **Carregando:** indicador enquanto a biblioteca do mapa e as páginas chegam. Os pins aparecem **progressivamente** a cada página recebida.
- **Erro total:** falha na 1ª página, estilo/tiles que não carregam, navegador sem WebGL ou `NEXT_PUBLIC_MAP_STYLE_URL` ausente (sem tentar carregar o mapa) → mensagem + "Tentar de novo" + "Voltar à lista" (R8).
- **Erro parcial:** falha numa página posterior à 1ª (2–4) mantém os pins já carregados e mostra aviso "Alguns resultados não carregaram" com "Tentar de novo" (repete só a página que falhou).
- **Truncamento:** acima do teto (P-3) mostra "Mostrando N de {totalCount} partidas. Refine os filtros para ver as demais." (texto neutro: com `Soon`/`Recent`/`Availability` os 200 são os primeiros pela ordenação ativa, não os mais próximos).
- **Sem localização conhecida:** `fitBounds` nos pins; sem pins, centro do Brasil (P-1).
- **Troca de visão:** `?view=mapa` na URL via `router.replace` (não empilha histórico); valor ausente ou inválido de `view` = Lista. Ao alternar, o mapa já criado **permanece montado e oculto** (P-8), evitando recriar o contexto WebGL e baixar os tiles de novo.
- **Anônimo em `/explorar?view=mapa`:** o redirecionamento passa a preservar a visão (`/login?redirect=/explorar?view=mapa`, codificado), reaproveitando a validação de destino já existente (`resolveSafeRedirectTarget`).
- **Cancelamento/retry:** ver D6.

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Pins no mapa | Must | Given resultados filtrados, When abrir o Mapa, Then cada partida aparece como pin na posição **aproximada** correta (célula de 2 casas) |
| R2 | Filtros compartilhados com a lista | Must | Given um filtro aplicado numa visão, When alternar para a outra, Then filtro, raio, ordenação e localização continuam aplicados |
| R3 | Mini-card ao tocar um pin | Must | Given um pin tocado, Then o mini-card mostra nome, categoria, horário e vagas e leva aos detalhes |
| R4 | Múltiplos pins próximos | Must | Given duas ou mais partidas na mesma coordenada aproximada ou muito próximas, Then todas continuam alcançáveis (pin agrupado lista todas; cluster separa ao aproximar) |
| R5 | Centralização inicial | Must | Given localização de referência conhecida, When abrir o mapa, Then centraliza nela com zoom que enquadra o círculo de `radiusKm`; sem ela, enquadra os pins (`fitBounds`) |
| R6 | Nenhum resultado | Must | Given nenhuma partida nos filtros, When abrir o mapa, Then mapa sem pins com a mensagem de vazio de `/explorar`, não erro |
| R7 (derivado) | Nenhuma coordenada exata sai do back | Must | Given `GET /api/v1/matches`, Then `latitude`/`longitude` vêm arredondadas a 2 casas e `distanceKm` a 1 casa; o JSON bruto não contém a coordenada armazenada. `GET /matches/{id}`, `/preview`, `/me/matches` e `/me/reservations` **continuam sem coordenada** (testes de JSON bruto existentes seguem valendo) |
| R8 (derivado) | Estados de erro e carregamento | Must | Ver "Fluxos e estados" (erro total, parcial, estilo não configurado, sem WebGL) |
| R9 (derivado) | Acessibilidade (WCAG AA, `DESIGN.md`) | Must | Pin focável por teclado com `aria-label` ("N partida(s) neste ponto"); mini-card com foco movido ao abrir, devolvido ao pin ao fechar, `Esc` fecha; seletor Lista/Mapa como grupo de toggle (padrão de `/minhas-partidas`, `DESIGN_SYSTEM.md`); contraste do marker ≥ 3:1 contra o mapa (WCAG 1.4.11) |

## Contratos de dados

**`GET /api/v1/matches` — dois ajustes aditivos (sem endpoint novo, sem migration):**

| Campo | Mudança | Regra |
|---|---|---|
| `latitude`, `longitude` | **novos** em cada item (`MatchListItem` + `MatchListItemResponse`) | `double`, de `MatchLocation.Coordinates` (`Y` = latitude, `X` = longitude), **arredondados no back a 2 casas** (`MidpointRounding.AwayFromZero`) — célula ≈ 1,1 km. Nunca a coordenada armazenada |
| `distanceKm` | passa a ter **1 casa decimal** (hoje exato) | Mesma regra de `GET /matches/{id}`; só na projeção — a **ordenação** continua por `ST_Distance` real |

- **Onde arredondar:** a consulta projeta `Coordinates.Y`/`.X` e a distância **crus**; o arredondamento acontece **em memória, depois de materializar**, nas duas ramificações do `Select` (`ListMatchesUseCase.cs:315-344`), como em `GetMatchDetailsUseCase.cs:216-219`. `Math.Round(double, int, MidpointRounding)` dentro da projeção do EF não é traduzido de forma confiável.
- Fonte de verdade: `MatchLocation.Coordinates`. Sem coluna nova, sem migration.
- Retenção/PII: coordenada de partida é dado do evento, não pessoal, mas só sai aproximada. A localização do **usuário** continua nunca persistida (só memória, 3 casas ao enviar).
- Front: `MatchListItem` (`web/components/match-card.tsx`) ganha `latitude`/`longitude`; `lib/match-pins.ts` agrupa itens por coordenada aproximada idêntica.
- Nenhum campo de organizador, e-mail, rua ou CEP entra no item.

## Integrações

| Sistema | Uso | Autenticação | Falha / limites |
|---|---|---|---|
| MapLibre GL JS + tiles do OpenStreetMap (navegador) | Mapa, pins e cluster (por `supercluster`) | **Nenhuma chave.** Estilo por URL configurável: `NEXT_PUBLIC_MAP_STYLE_URL` (claro) e `NEXT_PUBLIC_MAP_STYLE_URL_DARK` (escuro, opcional). Provedor candidato: OpenFreeMap (termos não confirmados, B4) | Estilo/tiles/WebGL falham ou URL ausente → estado de erro R8, sem retry automático. Limites e termos do provedor: A DEFINIR (B4) |
| Back `GET /api/v1/matches` | Fonte dos pins | Token JWT (como a lista) | Mesmos erros da lista; falha → R8 |

- Pins: marcadores do MapLibre (elementos HTML focáveis, nossos), com `aria-label` e foco por teclado. O **tema** escolhe `NEXT_PUBLIC_MAP_STYLE_URL_DARK` quando existir e o tema da UI for escuro; sem estilo escuro configurado usa o claro nos dois temas (P-5).
- Carregamento da biblioteca: `maplibre-gl` e `supercluster` entram por **import dinâmico só ao abrir a visão Mapa**, para não pesar a lista. O agrupamento (`supercluster`) roda sobre os pins já agrupados por coordenada (D3) e é testável em Vitest sem o mapa.
- **Flag fake (mecanismo):** `FakeMapView` só é usado quando `process.env.NODE_ENV !== "production" && process.env.NEXT_PUBLIC_MAPS_FAKE === "1"`, para o bundle de produção eliminar o código do fake (`NEXT_PUBLIC_*` é embutida no build). A `webServer` do `web/playwright.config.ts` passa `NEXT_PUBLIC_MAPS_FAKE: "1"`; com `reuseExistingServer`, um `next dev` já rodando sem a flag derruba o E2E, e isso é documentado em `web/e2e/README.md`. No Vitest, o `MapView` é **injetado/mockado**, sem depender de env.
- O `FakeMapView` expõe `data-center`, `data-zoom` e um botão por pin (`data-testid`), para testar R1/R4/R5 sem rede.

## Decisões e premissas

- **D1 — Visão de mapa dentro de `/explorar`** (confirmada pelo Bruno). Seletor Lista | Mapa com `?view=mapa`. O estado compartilhado (R2) é o mesmo `useState` de hoje, sem refatoração e sem risco de a localização vazar para URL/storage. O **ponto de entrada "Mapa"**: o `DESIGN.md` prevê um item de navegação que ainda não existe (não há navegação global). Nesta spec o acesso é o próprio seletor em `/explorar`; o item de navegação fica para quando a navegação global existir. (Alternativa descartada: rota `/mapa` + store global.)
- **D2 — Pins derivados da mesma resposta da lista**: sem endpoint novo nem segunda lógica de filtro.
- **D3 — Pins na mesma coordenada aproximada viram um pin agrupado** (R4): o cluster do SDK não separa pontos idênticos em zoom máximo.
- **D4 — `distanceKm` arredondado junto** para **alinhar a listagem ao detalhe**. O risco residual de trilateração é mantido (mesmo nível já aceito em `GET /matches/{id}`), não eliminado; a documentação diz isso.
- **D5 — Abstração `MapView`** (`MapLibreMapView`, `FakeMapView`) com interface mínima (`pins`, `center`/`zoom` ou `bounds`, `onSelect`).
- **D6 — Desenho de abort do mapa (decisão do Advisor, a):** o carregador de pins tem **refs próprios** (`mapAbortRef`/`mapRequestIdRef`), independentes dos da lista. Quando a visão é **Mapa**, a lista **não** busca (a busca da lista só roda com `view=lista`); a troca de filtro/raio/ordenação/localização dispara **uma** função única `onSearchInputsChanged` que aborta o carregamento ativo da visão corrente. Ao voltar à Lista, ela refaz a página 1 (barato). Assim não há requisições duplicadas nem invalidação cruzada.
- **D7 — Tecnologia do mapa (decisão do Bruno, 2026-12-11, ADR 0021):** MapLibre GL JS + `supercluster`, tiles OpenStreetMap sem chave, provedor configurável por variável. Substitui o Google Maps JavaScript previsto antes (que exigia chave de navegador, Map ID e cobrança por carga). Google fica só no back-end (geocodificação) e, no alvo, Places (spec 0015).
- **P-1** (não confirmada): centro padrão sem localização nem pins = centro do Brasil (-14.2, -51.9), zoom 4. Impacto: estético.
- **P-2** (não confirmada): tolerância dos testes de posição = a célula de arredondamento (0,01°). Impacto: baixo.
- **P-3** (não confirmada): teto de **200 pins** (4 requisições de 50). Impacto: partidas além do teto exigem refinar filtros.
- **P-4** (não confirmada): mini-card mostra nome, categoria, horário e vagas (R3); preço, nível e distância ficam nos detalhes.
- **P-5** (a confirmar, não bloqueante; depende de B4): tema escuro do mapa via `NEXT_PUBLIC_MAP_STYLE_URL_DARK` se o provedor oferecer estilo escuro; senão o estilo claro nos dois temas (desvio registrado do `DESIGN_SYSTEM.md`). Impacto: estético e de aderência ao design.
- **P-6** (não confirmada): rótulo do pin agrupado = quantidade; cor do marker = `--color-accent`, com contraste 3:1 checado manualmente contra o mapa; textos em pt-BR, não conferidos contra `BRAND.md` até a revisão final.
- **P-7** (não confirmada): `view` ≠ `mapa` (ausente ou inválido) = Lista.
- **P-8** (não confirmada): ao alternar Lista ↔ Mapa o mapa permanece montado e oculto (evita recriar o contexto WebGL e baixar os tiles de novo a cada alternância).
- **Dúvida em aberto:** só B4 (confirmar termos, limites e estilo escuro do provedor de tiles), que não bloqueia as Fatias 1–3 e deve ser resolvida antes da produção.

## Abordagem

1. Branch `feat/0016-interactive-map` a partir da `main` (feito); reler `page.tsx` e `ListMatchesUseCase.cs` antes de cada fatia.
2. **Fatia 1 (back + documentos):** estender `MatchListItem` e `MatchListItemResponse`/`ToResponse`; projetar `Y`/`X`/distância crus e arredondar em memória nas duas ramificações; reescrever as regras em `SECURITY.md`, `API.md`, `DATA.md`; criar o ADR 0022 (`proposto`, coordenada aproximada). A correção da spec (R1 "aproximada", clustering) e a troca de tecnologia (ADR 0021) **já foram feitas**.
3. **Fatia 2 (front, componente):** `lib/match-pins.ts`, `lib/maps-config.ts` (lê `NEXT_PUBLIC_MAP_STYLE_URL*` e a flag fake), `MatchMap` com `MapView`/`FakeMapView`/`MapLibreMapView`, mini-card, estados e acessibilidade; testada com `FakeMapView`.
4. **Fatia 3 (front, integração):** seletor Lista | Mapa e `?view=mapa` em `/explorar`; carregador de páginas com refs próprios (D6); redirecionamento anônimo preservando a visão; flag fake no Playwright; E2E.
5. **Fatia 4 (documentação restante e QA manual):** `QA.md`, `web/e2e/README.md` e o que a implementação revelar nos demais documentos (a decisão já está em `INTEGRATIONS.md`, `ARCHITECTURE.md`, `INFRASTRUCTURE.md`, `SECURITY.md`, `TESTING.md`, `DESIGN_SYSTEM.md` e no ADR 0021); verificação manual com o provedor de tiles real e WebGL (sem chave).
6. Cada fatia: código → testes → gates; parar ao fim de cada uma e perguntar (iteração contínua desabilitada, `RULES.md` §10).

## Fatias de implementação

| # | Fatia | Requisitos | Testes (E2E com Playwright) | Status |
|---|-------|-----------|------------------------------|--------|
| 1 | Back: `latitude`/`longitude` aproximadas e `distanceKm` com 1 casa em `GET /api/v1/matches` (DTO HTTP incluído); regra nova em `SECURITY.md`/`API.md`/`DATA.md`; ADR 0022 `proposto` (coordenada aproximada na listagem) | R1, R7 | **Integração xUnit (Postgres real; fixtures via `DbContext`):** (a) fixture com coordenada de **mais de 2 casas** (ex.: -23.55052, -46.633308) → resposta `-23.55`/`-46.63` e o JSON bruto **não contém** o valor armazenado; (b) meio-ponto negativo com `AwayFromZero` (valor escolhido sem erro de representação binária); (c) `distanceKm` com 1 casa (ex.: 3,8 exato) e ordenação por distância inalterada; (d) `GET /matches/{id}`, `/preview`, `/me/matches`, `/me/reservations` continuam sem coordenada (JSON bruto); (e) itens de série/ocorrências. Os testes existentes de 0008 (`MatchLocationDiscoveryTests.cs:55-57,100,133,208-209`) **seguem passando** (faixas ±0,5 e ordem monotônica) e devem ser reexecutados. Front: só `web/tests/match-card-link.test.tsx:15` tem fixture tipada e precisa dos dois campos | **concluída (2026-12-12)** — back-end 902/902 verdes (6 testes novos em `MatchMapCoordinatesTests`, mutações de 2 casas/`ToEven`/distância sem arredondar derrubam os testes), `dotnet format` limpo, lint e Vitest do front verdes; correção de desvio: `ST_Y`/`ST_X` não existem para `geography`, então a projeção traz o `Point` e lê `Y`/`X` em memória; ADR 0022 criado como `proposto`; spec e ADR 0021 já tinham sido feitos |
| 2 | Front: `MatchMap` completo com `FakeMapView` — agrupamento de pins, configuração, mini-card, estados (carregando, vazio, erro total/parcial, estilo não configurado) e acessibilidade | R1, R3, R4, R5, R6, R8, R9 | **Vitest** com o `MapView` injetado: mesma coordenada → 1 pin com N partidas; coordenadas distintas separadas; `data-center`/`data-zoom` coerentes com `radiusKm` (R5) e `fitBounds` sem localização; mini-card com os 4 dados e link com `occurrenceId`; foco ao abrir/fechar e `Esc`; vazio com a mensagem de `/explorar`; erro total com "Tentar de novo"/"Voltar à lista"; estilo não configurado = erro sem carregar o mapa; erro parcial mantém pins. **Sem cobertura automatizada do `MapLibreMapView` (risco registrado; coberto pela verificação manual da Fatia 4)** | **concluída (2026-12-12)** — `lib/match-pins.ts`, `lib/maps-config.ts`, `components/match-map.tsx` (`MapView`, `FakeMapView`, mini-card, estados, acessibilidade) e `components/maplibre-map-view.tsx` (MapLibre + supercluster, carregado por `React.lazy`); 38 testes novos (21 de lógica pura, 17 do `MatchMap`); front inteiro verde: lint, 707 Vitest, build de produção. O `MapLibreMapView` não tem cobertura automatizada (jsdom sem WebGL), como previsto |
| 3 | Front: seletor Lista \| Mapa em `/explorar`, `?view=mapa`, carregador de páginas com refs próprios, redirecionamento anônimo preservando a visão, flag fake no Playwright | R2, R5, R6, R8 | **Vitest:** filtro aplicado numa visão continua na outra; troca de filtro aborta só o carregamento da visão corrente; lista não busca com `view=mapa`; teto de 200 e texto neutro de truncamento; falha da página 3 = erro parcial; `view` inválido = Lista. **E2E Playwright** `web/e2e/interactive-map.spec.ts` (back/banco reais, mapa falso): semeia partidas, abre Mapa, vê o pin agrupado (R4), abre o mini-card, vai aos detalhes; aplica filtro, volta à Lista e o filtro persiste; vazio; anônimo em `?view=mapa` volta ao mapa depois do login | pendente | **concluída (2026-12-12)** — toggle Lista \| Mapa, `?view=mapa` derivado da URL (não de estado inicial: na hidratação `useSearchParams` pode vir vazio), carregador de pins com refs próprios (páginas de 50, cap 200, erro parcial com retry), lista sem busca na visão Mapa (refaz ao voltar se desatualizada), mapa montado e oculto ao alternar; `proxy.ts` preserva `?view=mapa` no redirect de anônimo (o E2E revelou que a camada 1 descartava a query); 11 Vitest em `explorar-map.test.tsx` + 2 em `proxy-protected-routes.test.ts`; E2E `interactive-map.spec.ts` 4/4 (mais `match-listing` e `match-discovery-filters` sem regressão) |
| 4 | Documentação restante e verificação manual com o provedor de tiles real | R1, R3, R5, R9 | Manual em dev (navegador com WebGL, sem chave): pins na posição aproximada, cluster ao afastar, atribuição visível, tema claro/escuro conforme o estilo disponível (P-5), teclado, contraste do marker; registrar em `QA.md`. **Depende de B4 só para a escolha do provedor em produção; não há chave a provisionar.** Opcional: smoke Playwright com o estilo interceptado (`page.route`) para exercitar o `MapLibreMapView` com WebGL | **concluída em parte (2026-12-12)** — `QA.md` (seção da 0016 + checklist manual), `e2e/README.md` e `INTEGRATIONS.md` atualizados; smoke com o MapLibre real em WebGL (swiftshader) executado em `next dev` e em build de produção com style interceptado: canvas, camada GeoJSON via worker, pin agrupado, mini-card, `Esc` e o ciclo Lista→Mapa ok; achou e corrigiu "Worker failed to load" (worker servido como estático). **Pendente: checklist manual com tiles reais e B4 (termos/limites/style escuro do provedor)** |

## Arquivos previstos

- `src/Modules/Matches/Application/ListMatchesUseCase.cs` — `Latitude`/`Longitude` em `MatchListItem`, arredondamento em memória, `DistanceKm` com 1 casa
- `src/Modules/Matches/Presentation/Controllers/MatchesController.cs` — `MatchListItemResponse` (+ XML doc) e `ToResponse`
- `src/Tests/Fecha11.Api.Tests/Matches/MatchMapCoordinatesTests.cs` (novo) e reexecução de `MatchLocationDiscoveryTests.cs` — integração
- `web/components/match-card.tsx` — tipo `MatchListItem`; `web/tests/match-card-link.test.tsx` — fixture
- `web/lib/match-pins.ts`, `web/lib/maps-config.ts` — lógica pura
- `web/components/match-map.tsx` — `MapView`, `FakeMapView`, `MapLibreMapView`, mini-card
- `web/app/explorar/page.tsx` — seletor, carregador de pins, `?view=mapa`, redirect anônimo
- `web/tests/match-pins.test.ts`, `web/tests/match-map.test.tsx`, `web/tests/explorar-map.test.tsx` — Vitest
- `web/e2e/interactive-map.spec.ts`, `web/e2e/README.md`, `web/playwright.config.ts` — E2E e flag fake
- `web/package.json` — `maplibre-gl`, `supercluster`, `@types/supercluster`
- `web/.env.local.example` — `NEXT_PUBLIC_MAP_STYLE_URL`, `NEXT_PUBLIC_MAP_STYLE_URL_DARK`, `NEXT_PUBLIC_MAPS_FAKE`
- `.specs/0016-interactive-map.md` — R1 "aproximada", §11 clustering, linha de Refinamento
- `.docs/API.md`, `.docs/SECURITY.md`, `.docs/DATA.md` (Fatia 1); `.docs/QA.md` (Fatia 4; `INTEGRATIONS`, `ARCHITECTURE`, `INFRASTRUCTURE`, `SECURITY`, `TESTING` e `DESIGN_SYSTEM` já receberam a decisão do mapa, ADR 0021)
- `.adrs/0022-<assunto>.md` — coordenada aproximada na listagem (nasce `proposto`; o 0021 já é a troca de tecnologia do mapa, aceito)

## Testes

- **Unitário (Vitest):** agrupamento, centro/zoom/bounds, configuração, mini-card, estados, foco/teclado, filtros compartilhados, abort por visão.
- **Integração (xUnit, Postgres real):** ver Fatia 1.
- **E2E (Playwright, back real, mapa falso):** fluxo da spec. Como o geocodificador de dev é fixo (e atende a busca manual), todos os pins caem no mesmo ponto e `distanceKm` é 0: prova o pin **agrupado** (R4); posições distintas e raio ficam na integração.
- **Manual:** navegador com WebGL e provedor de tiles real (sem chave); smoke opcional com estilo interceptado.
- **Gates (`QA.md`):** 1–6; dívidas pré-existentes (`dotnet format` em `Program.cs`, flake `confirmar-email`, `MatchListingTests` em banco sujo, estouro de paginação) não contam como regressão.

## Riscos e rollback

- **Risco:** coordenada aproximada contraria a regra atual do `SECURITY.md` → resolvido na própria Fatia 1 (regra reescrita no mesmo commit do código; o código nunca fica em conflito com o documento).
- **Risco residual (mantido):** trilateração via `distanceKm` a 0,1 km (igual ao detalhe). Não é piorado, mas não é fechado.
- **Risco:** `MapLibreMapView` sem cobertura automatizada (jsdom não tem WebGL) → mitigado por `FakeMapView` na lógica, agrupamento testado sem mapa (`supercluster`) e verificação manual da Fatia 4 (smoke opcional com Playwright).
- **Risco:** provedor de tiles sem SLA ou com termos que não admitam o uso em produção → estilo configurável por variável (troca sem código) e B4 antes da produção; mapa mantido montado (P-8) e biblioteca só ao abrir a visão Mapa para reduzir tráfego.
- **Risco:** o redirecionamento do login com `view` ampliar a superfície de open redirect → reaproveita `resolveSafeRedirectTarget`; teste cobre destino inválido.
- **Risco:** atribuição do OpenStreetMap/provedor ausente (licença) → atribuição visível é requisito (R9) e teste.
- **Rollback:** sem migration e sem dado alterado. Reverter o commit remove seletor, componente e os dois campos (aditivos); `distanceKm` volta a ser exato.

## Critério de pronto

- [x] B1, B3, D1 e a troca de tecnologia (D7) decididos pelo Bruno (2026-12-11); B4 (provedor de tiles) em aberto, não bloqueia a implementação
- [x] Plano revisado pelo Advisor (1ª revisão: REPROVADO; ajustes incorporados nesta versão; sem 2ª revisão)
- [ ] R1–R9 com teste passando (Vitest, xUnit, Playwright)
- [ ] JSON bruto de `GET /api/v1/matches` sem a coordenada armazenada (teste com fixture de mais de 2 casas)
- [ ] Gates 1–6 de `QA.md` verdes (ou só com dívida pré-existente documentada)
- [ ] Verificação manual com o provedor de tiles real registrada em `QA.md`
- [ ] `.docs/` atualizados, spec corrigida (já feita) e ADR 0022 (coordenada aproximada) criado como `proposto`
- [ ] Commits com autor `brunolucildo`, sem atribuição de IA; PR só a pedido

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| ~~B1 — coordenada nos pins~~ **Resolvida (2026-12-11): opção A**, 2 casas no back, `distanceKm` a 1 casa, `SECURITY.md`/`API.md` atualizados | Contrato e segurança | Resolvida | Bruno |
| ~~B2 — chave de navegador e Map ID do Google~~ **Eliminada em 2026-12-11** pela troca para MapLibre (ADR 0021): não há chave nem Map ID | — | Eliminada | — |
| ~~B3 — clustering~~ **Resolvida (2026-12-11):** `supercluster` com MapLibre (substitui `@googlemaps/markerclusterer`) | Dependências em `web/` | Resolvida | Bruno |
| ~~D1 — visão dentro de `/explorar`~~ **Confirmada (2026-12-11)** | Estrutura da tela | Resolvida | Bruno |
| **B4 — provedor de tiles:** confirmar termos de uso, limites e atribuição do OpenFreeMap (candidato) e se há estilo escuro; definir o valor padrão de `NEXT_PUBLIC_MAP_STYLE_URL`. Não foi possível confirmar na sessão (host fora da rede permitida) | Define se o provedor serve para produção e como o tema escuro é atendido (P-5) | Não (antes da produção) | Bruno |
| P-3 — teto de 200 pins | Partidas além do teto exigem refinar filtros | Não | Bruno |
