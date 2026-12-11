# Plano — Interactive map

- **Status:** rascunho — B1, B3 e D1 respondidos pelo Bruno em 2026-12-11; falta a revisão do Advisor para virar `pronto para implementar`. Fatia 5 (validação com chave real) segue bloqueada por B2
- **Slug:** interactive-map
- **Spec:** `.specs/0016-interactive-map.md`
- **Data:** 2026-12-11
- **Branch prevista:** `feat/0016-interactive-map` (criada a partir da `main` em `8532afb`)

## Contexto

As specs 0007/0008 entregaram a listagem `GET /api/v1/matches` e a tela `/explorar` com localização (GPS ou busca manual), raio, filtros e ordenação. A 0016 acrescenta uma **visualização alternativa** dos mesmos resultados: pins num mapa do Google Maps, mini-card ao tocar e alternância lista ↔ mapa sem perder filtros (R1–R6 da spec).

Fatos verificados no código e nos documentos que mudam o desenho (não estavam na spec):

1. **A listagem não devolve coordenadas.** `MatchListItem` (`src/Modules/Matches/Application/ListMatchesUseCase.cs`) tem `distanceKm`, mas não latitude/longitude. Sem elas não há pin (R1).
2. **`SECURITY.md` proíbe coordenadas em qualquer resposta** ("Coordenadas (latitude/longitude) nunca aparecem em nenhuma resposta"), e `API.md` repete a regra para detalhes/preview. O `BUSINESS.md` e o `SECURITY.md` pedem localização **aproximada** antes da aprovação. Logo, pin na coordenada exata viola um documento; a spec e o documento precisam ser conciliados (B1).
3. **Achado pré-existente (`SECURITY.md`, "Risco residual de trilateração"):** a listagem devolve `distanceKm` **sem arredondar**. Com coordenada aproximada nos pins, o `distanceKm` exato permitiria recuperar a posição real por trilateração (consultas com pontos diferentes) e anularia a aproximação. Os dois precisam andar juntos.
4. **Estado de `/explorar` é todo local** (`useState`/refs em `web/app/explorar/page.tsx`, 853 linhas): filtros, raio, ordenação e localização. A localização é PII em trânsito e **nunca** vai para URL nem storage (`lib/search-location.ts`, só memória). Não existe cabeçalho/navegação global: cada tela monta o próprio cabeçalho.
5. **Não existe Google Maps JavaScript no front.** Hoje só o back usa a chave (`GOOGLE_MAPS_API_KEY`, geocodificação). O navegador precisará de uma **chave própria**, pública por natureza, restrita por referrer.
6. **A premissa da spec §11 ("clustering nativo do SDK, sem lib de terceiro") não procede:** o Maps JavaScript API não tem clustering nativo. A solução oficial é `@googlemaps/markerclusterer`, pacote separado mantido pelo Google (B3, não bloqueante).
7. **A listagem é paginada** (máx. 50 por página, "Carregar mais"). O mapa precisa de mais de uma página para mostrar "as partidas descobertas".
8. **Em `Development`/E2E o geocodificador é falso** (`FakeAddressGeocoder`, ponto fixo -23.5505, -46.6333): toda partida semeada cai na **mesma coordenada**. Isso exercita, por acaso, o caso R4 (pins sobrepostos).

## Objetivo

Usuário autenticado alterna em `/explorar` entre **Lista** e **Mapa**. No mapa vê as partidas dos mesmos filtros/raio/localização como pins (agrupados quando próximos), toca num pin e lê um mini-card (nome, categoria, horário, vagas) com link para `/matches/{id}`. Nenhuma coordenada exata de partida sai do back. Aplicar um filtro numa visão e trocar para a outra mantém o filtro.

## Não-objetivos

- Filtro, critério ou ordenação novos; nova rota de busca paralela; desenho de área de busca livre (spec §1/§8).
- Upload/seleção de imagem (0015), promoção automática de lista de espera, qualquer item P2.
- Coordenada exata para participante confirmado/organizador no mapa (o endereço completo continua só nos detalhes, 0010 R10).
- Persistir localização do usuário ou estado de filtro em URL/storage (continua só em memória).
- Mapa na tela de detalhes ou em "Minhas partidas".
- Corrigir o estouro de `(page - 1) * pageSize` registrado em `QA.md` (dívida pré-existente, fora do escopo).

## Usuários e permissões

- Mesmo acesso de `/explorar`: autenticado com e-mail verificado (`403 email-not-verified` no endpoint, redirecionamento a `/login?redirect=...` no cliente).
- O pin mostra só **coordenada aproximada** (B1), nome, categoria, horário e vagas — o que a listagem já mostra. Nenhum dado de organizador ou de terceiros.
- A chave do navegador é pública; segurança dela vem de restrição por referrer e por API no console do Google (B2), nunca de segredo no bundle.

## Fluxos e estados

- **Caminho feliz:** `/explorar` → aplica filtros → alterna para **Mapa** → mapa centraliza na localização de referência (R5) → pins → toca um pin → mini-card → "Ver detalhes" leva a `/matches/{id}?occurrenceId=...`.
- **Pins sobrepostos (R4):** partidas com a **mesma coordenada aproximada** viram um único pin com contador; o mini-card lista todas (nenhuma fica escondida). Pins próximos mas distintos são agrupados em cluster (zoom ao tocar) e se separam ao aproximar.
- **Vazio (R6):** mapa renderiza sem pins e mostra a **mesma mensagem** de `/explorar` (`EMPTY_MESSAGE_WITH_LOCATION`/`WITHOUT_LOCATION`), não erro.
- **Carregando:** indicador enquanto as páginas de resultados chegam e enquanto o script do Maps carrega.
- **Erro:** falha ao carregar o script do Maps (chave ausente/negada, rede) ou os resultados → mensagem clara + botões "Tentar de novo" e "Voltar à lista" (a lista segue funcionando).
- **Truncamento:** acima do teto de pins (premissa P-3) mostra aviso "Mostrando as N partidas mais próximas; refine os filtros para ver as demais".
- **Sem localização conhecida:** o mapa enquadra os pins (`fitBounds`); sem pins, centro padrão do Brasil.
- **Cancelamento/retry:** mudar filtro/raio/ordenação/localização aborta o carregamento em voo (mesmo `AbortController` + contador de requisição de 0008); resposta antiga nunca sobrescreve a nova.

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Pins no mapa | Must | Given resultados filtrados, When abrir o Mapa, Then cada partida aparece como pin na posição aproximada correta (dentro da tolerância de B1) |
| R2 | Filtros compartilhados com a lista | Must | Given um filtro aplicado numa visão, When alternar para a outra, Then o mesmo filtro, raio, ordenação e localização continuam aplicados |
| R3 | Mini-card ao tocar um pin | Must | Given um pin tocado, Then o mini-card mostra nome, categoria, horário e vagas e leva aos detalhes |
| R4 | Múltiplos pins próximos | Must | Given duas ou mais partidas na mesma coordenada aproximada ou muito próximas, Then todas continuam alcançáveis (pin agrupado lista todas; cluster separa ao aproximar) |
| R5 | Centralização inicial | Must | Given localização de referência conhecida, When abrir o mapa, Then centraliza nela; sem ela, enquadra os pins |
| R6 | Nenhum resultado | Must | Given nenhuma partida nos filtros, When abrir o mapa, Then mapa sem pins com a mensagem de vazio de `/explorar`, não erro |
| R7 (novo, derivado) | Nenhuma coordenada exata sai do back | Must | Given qualquer resposta de `GET /api/v1/matches`, Then latitude/longitude vêm arredondadas conforme B1 e `distanceKm` com 1 casa decimal; o JSON bruto não contém a coordenada armazenada |
| R8 (novo, derivado) | Estados de erro e carregamento do mapa | Must | Given falha do Maps ou dos resultados, Then mensagem, "Tentar de novo" e "Voltar à lista" |

## Contratos de dados

**`GET /api/v1/matches` — dois ajustes aditivos (sem endpoint novo, sem migration):**

| Campo | Mudança | Regra |
|---|---|---|
| `latitude`, `longitude` | **novos** em cada item | `double`, derivados de `MatchLocation.Coordinates` e **arredondados no back** conforme B1 (recomendação: 2 casas, ≈ 1,1 km, `MidpointRounding.AwayFromZero`). Nunca a coordenada armazenada |
| `distanceKm` | passa a ser **arredondado a 1 casa** (hoje exato) | Mesma regra de `GET /matches/{id}` (decisão D6 da 0009); só na projeção — a **ordenação** continua por `ST_Distance` real |

- Fonte de verdade: `MatchLocation.Coordinates` (Matches). Sem coluna nova, sem migration.
- Retenção/PII: coordenada de partida é dado do evento, não pessoal; ainda assim exposta só aproximada. A localização do **usuário** continua nunca persistida (só memória do navegador, 3 casas ao enviar).
- Front: tipo `MatchListItem` ganha `latitude`/`longitude`; `lib/match-pins.ts` agrupa itens por coordenada aproximada idêntica.
- Nenhum campo de organizador, e-mail, rua ou CEP entra no item.

## Integrações

| Sistema | Uso | Autenticação | Falha / limites |
|---|---|---|---|
| Google Maps JavaScript API (navegador) | Renderizar o mapa, markers e clusters | Chave **de navegador** `NEXT_PUBLIC_GOOGLE_MAPS_BROWSER_KEY`, restrita por HTTP referrer (domínios do site + `localhost`) e por API (só Maps JavaScript API). **Distinta** da chave do servidor `GOOGLE_MAPS_API_KEY` | Script não carrega/chave negada → estado de erro R8; sem retry automático, só o botão. Cota/custo do plano pago: A DEFINIR (B2) |
| Back `GET /api/v1/matches` | Fonte dos pins | Token JWT (como a lista) | Mesmos erros da lista; falha → estado de erro |

- Carregamento do script: `@googlemaps/js-api-loader`, **só quando a visão Mapa é aberta** (não pesa na lista), uma vez por sessão.
- Teste automatizado nunca chama o Google: uma implementação **falsa** do mapa (`FakeMapView`) é ativada por `NEXT_PUBLIC_MAPS_FAKE=1` (só no E2E/dev; ignorada em produção). Ela renderiza os mesmos pins como botões com `data-testid`, de modo que o fluxo é testado sem rede e sem chave.

## Decisões e premissas

- **D1 — Visão de mapa dentro de `/explorar`, não rota `/mapa` separada** (reversível). Um seletor Lista | Mapa na própria tela, com `?view=mapa` na URL (sem PII). O estado compartilhado (R2) é o mesmo `useState` de hoje: zero refatoração do estado de 853 linhas e zero risco de a localização vazar para URL/storage. O item "Mapa" da navegação aponta para `/explorar?view=mapa`. Alternativa descartada: rota `/mapa` + extrair o estado para contexto/store global — mais código e mais risco de regressão da 0008 para o mesmo resultado observável.
- **D2 — Pins são derivados da mesma resposta da lista** (R2 da spec §7.2): sem endpoint novo, sem segunda lógica de filtro. O mapa carrega as páginas em sequência com `pageSize=50`.
- **D3 — Pins na mesma coordenada aproximada viram um pin agrupado** (R4). O cluster do SDK não separa pontos idênticos em zoom máximo; o agrupamento por coordenada garante "nenhuma partida escondida".
- **D4 — `distanceKm` arredondado junto** (fecha o achado pré-existente do `SECURITY.md`). (B1 = opção A, confirmada.)
- **D5 — Abstração `MapView`** com duas implementações (`GoogleMapView`, `FakeMapView`) atrás de uma interface mínima (`pins`, `center`, `onSelect`), para testar sem o Google.
- **P-1** (não confirmada): centro padrão sem localização nem pins = centro do Brasil (-14.2, -51.9), zoom 4. Impacto: só estética.
- **P-2** (não confirmada): tolerância dos testes de posição = metade da célula de arredondamento. Impacto: baixo.
- **P-3** (não confirmada): teto de **200 pins** (4 requisições de 50) e aviso de truncamento; a ordenação atual define quais entram. Impacto: partidas além do teto exigem refinar filtros.
- **P-4** (não confirmada): mini-card mostra nome, categoria, horário e vagas (R3); preço, nível e distância ficam nos detalhes. Impacto: baixo.
- **P-5** (não confirmada): estilo do mapa padrão do Google (sem tema escuro customizado nesta spec). Impacto: o tema escuro da UI não altera o mapa; avaliar `mapId`/estilo depois.
- **P-6** (não confirmada): rótulo do pin agrupado = quantidade; cor do marker = `--color-accent`; textos em pt-BR, não conferidos contra `BRAND.md` até a revisão final.
- **Dúvida em aberto:** só B2 (chave de navegador), que bloqueia apenas a Fatia 5. B1, B3 e D1 foram respondidos pelo Bruno em 2026-12-11.

## Abordagem

1. Criar a branch `feat/0016-interactive-map` a partir da `main` atualizada (feito) e ler `web/app/explorar/page.tsx` e `ListMatchesUseCase.cs` antes de cada fatia.
2. Back-end (Fatia 1): estender `MatchListItem` com `Latitude`/`Longitude` aproximadas e arredondar `DistanceKm` na projeção, nas duas ramificações do `Select` (com e sem localização).
3. Front, lógica pura (Fatia 2): `lib/match-pins.ts` (agrupar por coordenada, calcular centro/bounds) e `lib/maps-config.ts` (ler chave e flag fake), com testes Vitest.
4. Front, componente (Fatia 3): `components/match-map.tsx` com `MapView`, `FakeMapView`, `GoogleMapView` (loader + markerclusterer), mini-card, estados de carregando/vazio/erro.
5. Front, integração (Fatia 4): seletor Lista | Mapa e `?view=mapa` em `/explorar`; carregador de todas as páginas até o teto, reaproveitando `AbortController`/contador de requisição existentes; acesso ao mapa pelo item "Mapa".
6. Documentação, ADR e QA manual (Fatia 5).
7. Cada fatia: código → testes → gates relevantes; parar ao fim de cada uma e perguntar (iteração contínua desabilitada, `RULES.md` §10).

## Fatias de implementação

| # | Fatia | Requisitos | Testes (E2E com Playwright) | Status |
|---|-------|-----------|------------------------------|--------|
| 1 | Back: `latitude`/`longitude` aproximadas e `distanceKm` com 1 casa em `GET /api/v1/matches` | R1, R7 | Integração xUnit (Postgres real, fixtures via `DbContext` com coordenadas conhecidas): coordenada arredondada igual à esperada; JSON bruto sem a coordenada armazenada; `distanceKm` com 1 casa e ordenação por distância inalterada; itens de série/ocorrências; atualizar os testes de 0008 que assumem `distanceKm` exato | pendente |
| 2 | Front: agrupamento de pins e configuração | R1, R4, R5 | Vitest: itens com a mesma coordenada viram 1 pin com N partidas; coordenadas distintas ficam separadas; bounds/centro; leitura da chave e da flag fake | pendente |
| 3 | Front: `MatchMap` (fake + Google), mini-card, estados | R3, R4, R6, R8 | Vitest com `FakeMapView`: pin → mini-card com os 4 dados e link correto; pin agrupado lista todas; vazio com mensagem de `/explorar`; erro com "Tentar de novo" e "Voltar à lista" | pendente |
| 4 | Front: alternância Lista/Mapa em `/explorar`, carregador de páginas, filtros compartilhados | R1, R2, R5, R6 | Vitest: filtro aplicado na lista continua no mapa e vice-versa; troca de filtro aborta o carregamento anterior; truncamento no teto. **E2E Playwright** `web/e2e/interactive-map.spec.ts` (back e banco reais, mapa falso): cadastra/semeia partidas, abre Mapa, vê pins, toca, mini-card, vai aos detalhes; aplica filtro, volta à lista, filtro persiste; vazio | pendente |
| 5 | Documentação, ADR 0021 e QA manual com chave real | R7, R8 | Verificação manual em dev com chave real de navegador (B2): pins nas posições aproximadas, cluster ao afastar, tema claro/escuro; registrar em `QA.md`. **A parte documental (docs e ADR) pode ser feita sem a chave; a verificação manual fica bloqueada por B2** | pendente (verificação manual bloqueada por B2) |

## Arquivos previstos

- `src/Modules/Matches/Application/ListMatchesUseCase.cs` — `Latitude`/`Longitude` em `MatchListItem`, arredondamento, `DistanceKm` com 1 casa
- `src/Tests/Fecha11.Api.Tests/Matches/MatchLocationDiscoveryTests.cs` (+ novo `MatchMapCoordinatesTests.cs`) — integração
- `web/components/match-card.tsx` — tipo `MatchListItem` com os dois campos
- `web/lib/match-pins.ts`, `web/lib/maps-config.ts` — lógica pura
- `web/components/match-map.tsx` — `MapView`, `FakeMapView`, `GoogleMapView`, mini-card
- `web/app/explorar/page.tsx` — alternância, carregador de páginas, `?view=mapa`
- `web/tests/match-pins.test.ts`, `web/tests/match-map.test.tsx`, `web/tests/explorar-map.test.tsx` — Vitest
- `web/e2e/interactive-map.spec.ts` — Playwright
- `web/package.json` — `@googlemaps/js-api-loader`, `@googlemaps/markerclusterer` (B3)
- `web/.env.local.example` — `NEXT_PUBLIC_GOOGLE_MAPS_BROWSER_KEY`, `NEXT_PUBLIC_MAPS_FAKE`
- `.docs/API.md`, `.docs/SECURITY.md`, `.docs/DATA.md`, `.docs/INTEGRATIONS.md`, `.docs/INFRASTRUCTURE.md`, `.docs/DESIGN_SYSTEM.md`, `.docs/QA.md` — contrato, regra de coordenada, nova chave, variáveis, componente, testes
- `.adrs/0021-...md` — ADR da coordenada aproximada na listagem (nasce `proposto`)

## Testes

- **Unitário (Vitest):** agrupamento de pins, centro/bounds, configuração, mini-card, estados, filtros compartilhados, abortar carregamento.
- **Integração (xUnit, Postgres real):** coordenada arredondada, ausência da coordenada exata no JSON bruto, `distanceKm` com 1 casa, ordenação por distância preservada, paridade com a lista (mesmos ids para os mesmos filtros).
- **E2E (Playwright, back real, mapa falso):** fluxo completo da spec; como o geocodificador de dev é fixo, todos os pins caem no mesmo ponto, então o E2E prova o pin **agrupado** (R4). A prova de posições distintas fica na integração.
- **Manual:** chave real em dev (B2), pins nas posições aproximadas, cluster, mini-card, tema claro e escuro, erro com chave inválida.
- **Gates (`QA.md`):** 1–6 obrigatórios; dívidas pré-existentes conhecidas (`dotnet format` em `Program.cs`, flake do `confirmar-email`, `MatchListingTests` em banco sujo) não contam como regressão.

## Riscos e rollback

- **Risco:** expor coordenada aproximada contraria a regra atual do `SECURITY.md` → mitigado por B1 e por atualizar o documento na Fatia 5.
- **Risco:** trilateração via `distanceKm` exato anularia o arredondamento → D4 (arredondar na mesma fatia).
- **Risco:** custo/cota do Maps JavaScript (cobrado por carga de mapa) → script só ao abrir a visão Mapa; cota A DEFINIR (B2).
- **Risco:** mudar `distanceKm` quebra testes e talvez o texto do card (0008) → Fatia 1 atualiza testes e confere o card.
- **Risco:** chave de navegador sem restrição vira vazamento de cota → restrição por referrer e por API é pré-requisito da Fatia 5.
- **Rollback:** sem migration e sem dado alterado. Reverter o commit remove o seletor, o componente e os dois campos; o contrato volta ao anterior (campos aditivos).

## Critério de pronto

- [x] B1, B3 e D1 respondidos pelo Bruno (2026-12-11); B2 em aberto só para a Fatia 5
- [ ] Plano revisado pelo Advisor e marcado `pronto para implementar`
- [ ] R1–R8 com teste passando (Vitest, xUnit, Playwright)
- [ ] JSON bruto de `GET /api/v1/matches` não contém a coordenada armazenada (teste)
- [ ] Gates 1–6 de `QA.md` verdes (ou só com dívida pré-existente documentada)
- [ ] Verificação manual com chave real registrada em `QA.md`
- [ ] `.docs/` atualizados (API, SECURITY, DATA, INTEGRATIONS, INFRASTRUCTURE, DESIGN_SYSTEM, QA) e ADR 0021 criado como `proposto`
- [ ] Commit com autor `brunolucildo`, sem atribuição de IA, PR aberto só a pedido

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| ~~**B1 — Coordenada nos pins.**~~ **Resolvida em 2026-12-11: opção A** — arredondar a 2 casas decimais no back (≈ 1,1 km), arredondar `distanceKm` da listagem a 1 casa e atualizar o `SECURITY.md`/`API.md` na Fatia 5. Descartadas: (B) deslocamento determinístico e (C) coordenada exata | Define o contrato, a regra de segurança e a granularidade do mapa | Resolvida | Bruno |
| **B2 — Chave de navegador do Google Maps JavaScript.** Precisa existir, com restrição por referrer e por API, e o orçamento/cota do mapa precisa ser definido. **Decisão do Bruno em 2026-12-11: implementar sem chave por ora** | Fatias 1–4 andam com o mapa falso; a Fatia 5 (validação manual real) e o "pronto" da spec ficam pendentes até a chave existir | **Sim** só para a Fatia 5 (credencial/serviço externo); as Fatias 1–4 não dependem | Bruno (provisionar a chave quando quiser) |
| ~~**B3 — Biblioteca de clustering.**~~ **Resolvida em 2026-12-11:** `@googlemaps/js-api-loader` + `@googlemaps/markerclusterer` (oficiais do Google). A premissa "nativo do SDK" da spec §11 não existe e deve ser corrigida na spec | Duas dependências novas em `web/` | Resolvida | Bruno |
| ~~D1 — visão dentro de `/explorar` em vez de rota `/mapa`~~ **Confirmada em 2026-12-11** | Estrutura da tela | Resolvida | Bruno |
| P-3 — teto de 200 pins | Partidas além do teto exigem refinar filtros | Não | Bruno |
