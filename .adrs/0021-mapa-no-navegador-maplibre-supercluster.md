# 0021 — Mapa no navegador: MapLibre GL JS + supercluster, com tiles do OpenStreetMap sem chave

- **Status:** aceito (por Bruno Silva em 2026-12-11)
- **Data:** 2026-12-11

## Contexto

A spec `0016-interactive-map` pede uma visualização em mapa dos resultados de `/explorar`. Os documentos (`ARCHITECTURE.md`, `INTEGRATIONS.md`) e a própria spec partiam do **Google Maps Platform** também para o mapa exibido no navegador, e a spec supunha "clustering nativo do SDK".

Ao planejar, apareceram três custos do Google Maps JavaScript API para o navegador: (1) uma **chave pública própria**, restrita por referrer, distinta da chave do servidor; (2) um **Map ID** para usar `AdvancedMarkerElement` e para o tema escuro; (3) **cobrança por carga de mapa**, num projeto com orçamento zero (ADR 0005). Além disso, o Maps JavaScript **não tem clustering nativo** (a premissa da spec §11 não procede) e passaria a enviar ao Google a posição de visualização do usuário.

O Bruno decidiu em 2026-12-11 trocar a tecnologia do mapa do navegador. O Google Maps Platform **continua** no back-end para geocodificação (`GoogleMapsAddressGeocoder`, specs 0006/0008) e para imagens de local via Google Places (spec 0015): esta decisão não os altera.

## Decisão

O mapa exibido no navegador usa **MapLibre GL JS** (renderização) e **supercluster** (agrupamento de pins por dados), com **tiles vetoriais do OpenStreetMap servidos por um provedor sem chave**. O provedor e o estilo são **configuráveis por variável de ambiente** (`NEXT_PUBLIC_MAP_STYLE_URL`, e `NEXT_PUBLIC_MAP_STYLE_URL_DARK` opcional), para trocar de provedor sem mudar código. O candidato inicial é o **OpenFreeMap**; seus termos de uso, limites e estilos disponíveis **não foram confirmados** nesta decisão (o host não era alcançável na sessão que a registrou) e devem ser confirmados antes da produção (ver Consequências).

O resto do desenho da spec 0016 não muda: o componente fica atrás da abstração `MapView` (`MapLibreMapView` e `FakeMapView`), os pins vêm de `GET /api/v1/matches` e a coordenada exposta é aproximada (ADR de coordenada aproximada, a criar na Fatia 1 do plano).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Google Maps JavaScript API + `@googlemaps/markerclusterer` (decisão anterior) | Estilo e dados familiares; clustering oficial | Chave de navegador e Map ID a provisionar; cobrança por carga de mapa; envia a posição de visualização ao Google; sem clustering nativo | Custo e provisionamento incompatíveis com orçamento zero; Bruno decidiu trocar |
| MapLibre GL + supercluster + tiles OSM sem chave (escolhida) | Sem chave, sem cobrança por carga, código aberto; tema por estilo; clustering por dados, testável sem mapa | Depende de um provedor de tiles sem SLA; exige WebGL; marcadores desenhados por nós; atribuição obrigatória | — |
| Leaflet + tiles raster do OSM | Mais simples | O servidor público do OSM não admite uso pesado em produção; sem tiles vetoriais nem tema escuro | Só serve para desenvolvimento ou tráfego mínimo |
| MapLibre + provedor com chave e cota grátis (MapTiler, Stadia) | Mais estável, com termos claros | Reintroduz chave e cota a administrar | Pode ser o destino futuro se o provedor sem chave não bastar; a configuração por variável já permite a troca |
| MapLibre + PMTiles hospedado por nós (Protomaps) | Sem dependência de terceiros | Infraestrutura e armazenamento próprios | Desproporcional para o MVP |

## Consequências

- **Positivas:** some a pendência da chave de navegador e do Map ID (B2 do plano 0016); sem cobrança por carga de mapa; a posição de visualização deixa de ir ao Google (vai ao provedor de tiles); o tema escuro vira questão de estilo; o agrupamento é feito sobre dados, então é testável em Vitest sem renderizar o mapa.
- **Negativas:** dependência de um provedor de tiles sem SLA pago; o MapLibre exige WebGL (sem WebGL o mapa cai no estado de erro R8 com "Voltar à lista"); os marcadores e o mini-card são nossos (acessibilidade por teclado a cargo da implementação); **atribuição obrigatória** na tela do mapa ("© OpenStreetMap contributors" e a do provedor).
- **Pendências registradas (não bloqueiam as Fatias 1–3):** (a) confirmar termos, limites de uso e atribuição do provedor escolhido antes da produção; (b) confirmar se o provedor oferece estilo escuro (se não, ou se usa o estilo claro nos dois temas, como desvio registrado do `DESIGN_SYSTEM.md`, ou se usa outro estilo configurado); (c) definir o valor padrão de `NEXT_PUBLIC_MAP_STYLE_URL`.
- **Impacto em código e operação:** `web/package.json` ganha `maplibre-gl` e `supercluster` (e `@types/supercluster`); nenhuma mudança de back-end por esta decisão; nenhuma chave nova; variáveis `NEXT_PUBLIC_MAP_STYLE_URL`, `NEXT_PUBLIC_MAP_STYLE_URL_DARK` e `NEXT_PUBLIC_MAPS_FAKE` (esta só fora de produção). `INTEGRATIONS.md`, `ARCHITECTURE.md`, `INFRASTRUCTURE.md`, `SECURITY.md`, `TESTING.md`, `DESIGN_SYSTEM.md`, a spec 0016 e o plano 0016 foram atualizados com esta decisão.
