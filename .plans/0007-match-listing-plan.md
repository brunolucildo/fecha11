# Plano — Match listing

- **Status:** concluído
- **Slug:** match-listing
- **Spec:** `.specs/0007-match-listing.md`
- **Data:** 2026-12-07

## Contexto

Spec 0006 (`feat/match-creation`, já mesclada em `main`) criou o domínio central (`Match`/`MatchOccurrence`/`MatchLocation`), mas não existe nenhuma forma de ver as partidas criadas — nem endpoint de listagem, nem tela. Esta spec entrega a primeira experiência de descoberta (`BUSINESS.md`: "a experiência principal da aplicação é descobrir partidas próximas"), na versão mais simples possível: uma lista paginada, ordenada por data, sem localização/filtros (isso é `0008`).

**Branch:** `feat/match-listing`, criada a partir de `main` (já com spec 0005 e 0006 mescladas — sem risco de conflito de sequenciamento como na 0006).

## Objetivo

Usuário autenticado (com e-mail verificado) vê uma lista paginada das ocorrências de partida futuras e ativas, ordenadas por data/hora crescente, cada uma com os campos exigidos pelo card (capa, nome, categoria, nível, data/horário, vagas disponíveis, preço). Estado vazio quando não há partidas futuras.

## Não-objetivos

- Localização, distância, busca por endereço, filtros, ordenações além de "mais próximas" — `0008`.
- Página de detalhes da partida (clique no card) — `0009`. Nesta spec o card é informativo, sem link/botão de ação (o botão "Entrar" do design aprovado depende da tela de detalhes, que ainda não existe — adicioná-lo agora criaria um link morto).
- Vagas disponíveis reais a partir de reservas confirmadas — `0010`. Nesta spec, `availableSlots = TotalCapacity` (documentado como proxy temporário no DTO e no código, conforme risco já registrado na spec).
- Bairro/cidade/distância no card — fora do escopo explícito da spec (adiado para 0008, quando a busca por localização expuser esses dados de forma consistente com o mascaramento de `BUSINESS.md` regra 5).
- Navegação inferior (Explorar/Mapa/+/Minhas/Perfil) do design aprovado — ainda não existe em nenhuma tela do projeto; não é desta spec criá-la (ver "Decisões e premissas").

## Usuários e permissões

- Mesma política das demais rotas principais (`BUSINESS.md` regra 1): só usuário autenticado com e-mail verificado (`Policies.EmailVerified`) acessa a listagem — mesmo padrão do restante de `MatchesController`. Sem papel separado; qualquer usuário vê a lista completa (não há dono/visibilidade restrita nesta spec).
- Rota do front (`/explorar`) protegida nas duas camadas já estabelecidas (ADR 0009 item 6): `proxy.ts` (edge, presença do cookie) + client-side (`AuthProvider`, redirect se `anonymous`) — mesmo padrão de `/perfil`/`/partidas/criar`.

## Fluxos e estados

- **Caminho feliz:** usuário autenticado abre `/explorar` → vê a primeira página de ocorrências futuras/ativas, ordenada por data crescente, com os campos do card.
- **Vazio:** nenhuma ocorrência futura/ativa — estado vazio dedicado, não tela em branco nem erro.
- **Carregando:** indicador enquanto a primeira página carrega.
- **Erro:** falha de rede/API mostra mensagem de erro com botão "Tentar de novo" (reexecuta a mesma busca).
- **Paginação:** botão "Carregar mais" ao final da lista quando há mais páginas; carrega a próxima página e acrescenta à lista existente (sem recarregar a página inteira) — mais simples que paginação numerada para uma lista "carregar mais" tipo feed, sem preferência contrária registrada na spec. Se a chamada de uma página seguinte falhar, os itens já carregados **permanecem na tela** (não somem) e aparece um erro inline só naquele ponto (abaixo do último item), com um botão "Tentar de novo" que repete só aquela página — nunca um erro de tela cheia depois da primeira página já ter carregado com sucesso.
- **Sucesso parcial:** não se aplica (leitura, sem efeito colateral).
- **Cancelamento/retry:** botão de "tentar de novo" no estado de erro (mesmo botão que o caminho feliz usa para a primeira carga).

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Listar ocorrências futuras, não canceladas | Must | Given ocorrências com `StartsAt` passado, `Status=Cancelled`, ou `Match.Status=Cancelled`, When `GET /api/v1/matches`, Then nenhuma delas aparece na resposta |
| R2 | Paginação (offset/limit) | Must | Given mais ocorrências do que `pageSize`, When listar, Then a resposta vem com `page`, `pageSize`, `totalCount` e indicador de mais páginas (`hasNextPage`); `page`/`pageSize` inválidos (≤0, não numérico, `pageSize` > 50) são normalizados para os defaults/teto, nunca `400` (endpoint de leitura, sem efeito colateral) |
| R3 | Ordenação por data crescente, estável sob paginação | Must | Given múltiplas ocorrências futuras, When listar, Then vêm ordenadas por `StartsAt` crescente e, em caso de empate (mesmo `StartsAt`), por `OccurrenceId` crescente (desempate determinístico — sem ele, duas ocorrências com o mesmo horário podem duplicar ou pular entre páginas sob offset/limit) |
| R4 | Campos do card | Must | Given uma ocorrência na lista, Then a resposta traz `matchId`, `occurrenceId`, `name`, `sportCategoryId`, `competitionLevelId`, `startsAt`, `endsAt`, `isFree`, `pricePerParticipant`, `totalCapacity`, `availableSlots` (= `totalCapacity` nesta spec, documentado), `coverImageUrl` |
| R5 | Estado vazio | Must | Given nenhuma ocorrência futura/ativa, When listar, Then a API devolve `200` com `items: []` e a tela mostra um estado vazio dedicado, não um erro |

## Contratos de dados

Nenhuma entidade nova, nenhuma migration — leitura de `Match`/`MatchOccurrence`/`SportCategory`/`CompetitionLevel` (já existentes, spec 0006). Novo DTO de resposta (`Presentation/Controllers/MatchesController.cs`, mesmo arquivo dos DTOs de 0006):

```csharp
public sealed record ListMatchesResponse(
    IReadOnlyList<MatchListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasNextPage);

public sealed record MatchListItemResponse(
    Guid MatchId,
    Guid OccurrenceId,
    string Name,
    string SportCategoryId,
    string CompetitionLevelId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsFree,
    decimal? PricePerParticipant,
    int TotalCapacity,
    int AvailableSlots,
    string CoverImageUrl);
```

`AvailableSlots`: XML doc explícito marcando que é `TotalCapacity` até a spec 0010 (reservas confirmadas) existir — mesmo texto do risco já registrado na spec, para não ser confundido com o valor final por quem ler o código depois.

Nenhum dado sensível novo exposto: sem endereço/localização no card (ver "Não-objetivos").

## Integrações

Nenhuma integração nova. Não chama Google Maps (sem geocodificação numa leitura).

## Decisões e premissas

- **Decisão:** sem rate limit dedicado no `GET /api/v1/matches` — mesmo raciocínio já aplicado a `GET/PUT /api/v1/me/*` (spec 0005, `API.md`): leitura autenticada, não sensível a força bruta/custo externo (ao contrário de `POST`/`PATCH /api/v1/matches`, que chamam o Google Maps).
- **Decisão:** estratégia de paginação **offset/limit**, resolvendo o `⚠ A DEFINIR` de `API.md` ("Paginação") na direção que o próprio documento já recomendava ("offset/limit é suficiente para a escala pequena do MVP") — registrado em ADR curto (ver "Registrar ADR" abaixo), pendente de confirmação explícita do responsável, mas implementado desde já (decisão reversível, documentada, com recomendação pré-aprovada no próprio `API.md`) para não bloquear a spec: se o responsável discordar, é só trocar a estratégia numa spec futura sem migration envolvida.
- **Decisão:** página/tamanho de página default = **1**/**20** (premissa já registrada na spec, não bloqueante), teto de `pageSize` = **50** (novo, para não permitir uma página absurda numa rota sem rate limit — reversível, registrado aqui como premissa).
- **Decisão:** rota do front é **`/explorar`** (nome do item de navegação em `DESIGN.md`/PRD §6) — a spec não fixa a rota; escolhida por consistência com o rótulo já aprovado no design, evitando reaproveitar `/` (que hoje é uma landing estática, fora do escopo mexer).
- **Decisão:** card desta spec **não** inclui bairro/distância (ver "Não-objetivos") nem botão de ação ("Entrar" do design aprovado aponta para a tela de detalhes, `0009`, que ainda não existe) — a tela aprovada em `.docs/assets/screens/explorar-*.png` mistura a visão final de 0007+0008+0009; esta spec implementa só o subconjunto de campos que `R4`/a spec pedem. Sem busca por endereço, abas de data nem chips de filtro (tudo `0008`).
- **Decisão:** constantes de categoria/nível (`SPORT_CATEGORIES`/`COMPETITION_LEVELS`, hoje duplicáveis só em `app/partidas/criar/page.tsx`) são extraídas para `web/lib/match-reference-data.ts` e reaproveitadas pela tela nova — pequeno refactor justificado (evita duplicar a mesma lista fixa em dois arquivos), sem mudar o comportamento de `criar/page.tsx`.
- **Decisão:** `ListMatchesUseCase` (Application) projeta para registros próprios da camada (`ListMatchesResult`/`MatchListItem`, dentro de `ListMatchesUseCase.cs`) — nunca devolve `ListMatchesResponse`/`MatchListItemResponse` (tipos de Presentation) diretamente, mesma regra de camadas de `CreateMatchUseCase`/`UpdateMatchUseCase` (Application não depende de Presentation). O controller mapeia `ListMatchesResult` → `ListMatchesResponse`. `CoverImageUrl` vem de `MatchCoverImage.FallbackUrl` (mesma constante de 0006), atribuído no controller (ou no use case — qualquer um dos dois, desde que não vire uma coluna persistida).
- **Decisão:** `ListMatchesUseCase` recebe `TimeProvider` por injeção de construtor (mesmo padrão de `CreateMatchUseCase`, spec 0006) para resolver "agora" na filtragem de `StartsAt` — nunca `DateTimeOffset.UtcNow` direto, para o teste poder controlar o relógio.
- **Decisão:** o índice de `MatchOccurrence.StartsAt` sugerido em `DATA.md` ("Índices críticos", linha "índice por data/hora, para ordenação") **não** é criado nesta spec — `DATA.md` também registra a premissa de escala pequena ("sem necessidade de índices... além do básico no MVP"), e esta spec não teria como medir se o índice é necessário de verdade. Revisitar na spec 0008 (descoberta), que vai combinar esse filtro com busca geográfica e tem mais chance de expor um problema de performance real.
- **Decisão:** como ainda não existe navegação inferior nem link nenhum para `/explorar` em nenhuma tela, esta spec adiciona um link "Explorar partidas" em `/perfil` (mesmo padrão do link "Criar partida" adicionado pela spec 0006 na mesma tela) — sem isso, a tela ficaria inacessível pela UI, só por URL direta. Navegação inferior completa (Explorar/Mapa/+/Minhas/Perfil) continua fora do escopo (ver "Não-objetivos").
- **Dúvida em aberto:** nenhuma bloqueante.

## Abordagem

1. Back-end: `ListMatchesUseCase` (Application, com `TimeProvider` injetado) — query sobre `MatchOccurrence`/`Match`, filtro (`StartsAt > now`, `MatchOccurrence.Status = Active`, `Match.Status = Active`), ordenação por `StartsAt` crescente com desempate por `OccurrenceId`, paginação, projeção direta (`Select`) para `ListMatchesResult`/`MatchListItem` (registros de Application, nunca os DTOs de Presentation) para evitar carregar entidades inteiras.
2. Back-end: `GET /api/v1/matches` em `MatchesController` (mesmo controller, sem rate limit dedicado), mapeando `ListMatchesResult` → `ListMatchesResponse`/`MatchListItemResponse`, normalização de `page`/`pageSize`.
3. Testes de integração (xUnit): ordenação (incluindo empate de `StartsAt`), filtro de futuras/canceladas (fixtures inseridas direto via `DbContext`, incluindo `StartsAt` passado — só possível inserindo direto, já que `POST /api/v1/matches` rejeita data passada), paginação (mais itens que `pageSize`, `hasNextPage`), estado vazio, normalização de parâmetros inválidos.
4. Front-end: `web/lib/match-reference-data.ts` (extração), `MatchCard` (componente), tela `/explorar` (loading/vazio/erro/paginação "carregar mais", com o comportamento de falha parcial descrito em "Fluxos e estados"), link "Explorar partidas" em `/perfil`, proteção de rota (`proxy.ts` + client-side).
5. Testes front-end: Vitest (estados da tela, incluindo falha ao carregar a 2ª página) + Playwright E2E (caminho feliz: criar partidas via API autenticada, abrir `/explorar`, ver a lista; estado vazio; visitante não autenticado redirecionado).

## Fatias de implementação

| # | Fatia | Requisitos | Testes (incluindo E2E, quando houver fluxo; Playwright) | Status |
|---|---|---|---|---|
| 1 | Back-end — `GET /api/v1/matches` (listagem, filtro, ordenação, paginação) | R1, R2, R3, R4, R5 | Testes de integração: futuras vs. passadas, ativas vs. canceladas (partida e ocorrência), ordenação (incluindo empate de `StartsAt`), paginação com mais itens que uma página, normalização de `page`/`pageSize` inválidos, estado vazio, forma do DTO (`availableSlots`/`coverImageUrl`) | **Concluída.** Dev implementou `ListMatchesUseCase` (Application, `TimeProvider` injetado, projeção direta para `ListMatchesResult`/`MatchListItem`) e `GET /api/v1/matches` em `MatchesController` (verificado por leitura direta do código: camadas corretas, sem rate limit, `CoverImageUrl` só no controller). Build independente limpo. Tester escreveu `MatchListingTests.cs` (17 testes) e, no primeiro ciclo, achou um bug real: `page`/`pageSize` não numéricos (`?page=abc`) causavam `400` automático do model binding do `[ApiController]` antes de `ListMatchesUseCase` normalizar — violava R2. Devolvido ao Dev (ciclo 1 de correção): trocou o binding para `string?` com `int.TryParse` manual, caindo no mesmo caminho de normalização dos valores numéricos fora da faixa. Rerun independente: **17/17 passando**; suíte completa do back-end (`dotnet test src/Fecha11.slnx`): **198/198 passando** (181 pré-existentes + 17 novos), build limpo. | concluída |
| 2 | Front-end — tela `/explorar` (lista, card, estados, paginação) + link de acesso em `/perfil` | R1, R2, R3, R4, R5 | Vitest: loading/vazio/erro/retry/"carregar mais" (sucesso e falha, itens já carregados preservados)/campos do card. Playwright E2E: caminho feliz (partidas criadas via API → lista visível, ordenada), estado vazio, redirecionamento de visitante não autenticado | **Concluída.** Dev implementou `lib/match-reference-data.ts` (extração sem mudar `criar/page.tsx`), `components/match-card.tsx`, `app/explorar/page.tsx` (loading/vazio/erro+retry/lista/"carregar mais" com falha parcial preservando itens já carregados, conforme "Fluxos e estados"), o link "Explorar partidas" em `/perfil` e a proteção de rota em `proxy.ts` — verificado por leitura direta dos 6 arquivos; `npm run lint` e `npm run build` rodados de forma independente, limpos; suíte Vitest pré-existente (75/75) sem regressão. Tester escreveu `tests/explorar.test.tsx` (9 testes: loading, vazio, erro+retry na 1ª página inclusive falha de rede, lista na ordem recebida, campos do card incluindo preço BRL/"Gratuito", "carregar mais" sucesso e falha com retry isolado da página 2, redirecionamento de anônimo) e `e2e/match-listing.spec.ts` (2 testes Playwright: caminho feliz com 3 partidas semeadas via API fora de ordem de `startsAt`, percorrendo "carregar mais" até encontrá-las e confirmando ordem crescente; redirecionamento de visitante sem sessão). **Desvio registrado:** sem E2E de estado vazio — o banco de desenvolvimento usado pelo Playwright é real e persistente entre execuções (sem endpoint de reset, cancelamento é terminal), então nunca há garantia não destrutiva de zero ocorrências futuras; R5 fica coberto pelo Vitest (cenário 2) e por `MatchListingTests.cs` (Fatia 1). Verificação independente: Vitest completo **84/84** passando; `e2e/match-listing.spec.ts` isolado **2/2** passando (rodado duas vezes, Postgres local confirmado no ar). **Achado fora do escopo desta fatia:** a suíte Playwright completa (gate 8, não obrigatório em PR por `QA.md`) tem um flake pré-existente e não relacionado a esta spec em `confirmar-email/page.tsx` (não tocado neste diff) — hipótese do Tester: dupla invocação do efeito de confirmação sob `reactStrictMode` aborta a 1ª chamada mas o token já foi consumido, e a 2ª recebe `400`. Registrado para decisão futura, não bloqueia esta spec (gate 8 não é obrigatório em PR). | concluída |

## Arquivos previstos

- `src/Modules/Matches/Application/ListMatchesUseCase.cs` — novo, query de listagem.
- `src/Modules/Matches/Presentation/Controllers/MatchesController.cs` — novo endpoint `GET` + DTOs novos.
- `src/Tests/Fecha11.Api.Tests/Matches/MatchListingTests.cs` — novo.
- `web/lib/match-reference-data.ts` — novo (extraído de `criar/page.tsx`).
- `web/app/partidas/criar/page.tsx` — import das constantes extraídas, sem mudança de comportamento.
- `web/app/explorar/page.tsx` — novo.
- `web/components/match-card.tsx` — novo.
- `web/proxy.ts` — adicionar `/explorar` a `PROTECTED_ROUTE_PREFIXES` e ao `matcher`, e atualizar o comentário que hoje diz "a listagem/0007 ainda não existe".
- `web/app/perfil/page.tsx` — novo link "Explorar partidas" (ver "Decisões e premissas").
- `web/tests/explorar.test.tsx` — novo.
- `web/e2e/match-listing.spec.ts` — novo.
- `.docs/API.md` — nova seção "Endpoints de listagem de partida (spec 0007)"; resolver o `⚠ A DEFINIR` de "Paginação" (seção própria **e** a linha correspondente na tabela "Decisões e premissas" do mesmo arquivo).
- `.docs/ARCHITECTURE.md` — status/escopo do alvo.
- `.docs/DESIGN_SYSTEM.md` — resolver o `⚠ A DEFINIR` do contrato de `MatchCard` (props e estados), hoje adiado para "quando a spec da tela for implementada" — é agora.
- `.adrs/0011-paginacao-offset-limit.md` — já criado (ver acima), só falta referenciar no relatório final.

## Testes

- **Unitário/Integração (back):** `MatchListingTests.cs` — ver fatia 1.
- **Front (Vitest):** `explorar.test.tsx` — ver fatia 2.
- **E2E (Playwright):** `match-listing.spec.ts` — ver fatia 2.
- **Manual:** checklist de `QA.md` (responsividade, teclado, tema claro/escuro, console sem erro).

## Riscos e rollback

- **Risco:** `availableSlots = TotalCapacity` é uma simplificação que muda quando `0010` existir — mitigado por `AvailableSlots` ter XML doc explícito e o campo já se chamar de forma genérica (não `"totalSlots"`, que sugeriria algo estático), igual ao mitigado já registrado na própria spec.
- **Risco:** estratégia de paginação (ADR 0011) fica pendente de confirmação explícita do responsável — mitigado por ser reversível (endpoint novo, sem consumidor além desta spec e da 0008 futura) e por já seguir a recomendação que o próprio `API.md` registrava.
- **Como reverter:** remover o endpoint e a tela (nenhuma outra spec depende de `GET /api/v1/matches` ainda); sem migration, sem dado persistido novo.

## Critério de pronto

- [x] R1–R5 com teste automatizado passando (17 testes de integração back + 9 Vitest + 2 Playwright).
- [x] Gates 1–6 de `QA.md` verdes (gate 2, `dotnet format`, acusa só a dívida pré-existente de `Program.cs:171-175`, já registrada desde a spec 0006, fora do diff desta spec). Gate 8 (Playwright completo) tem um flake pré-existente não relacionado em `confirmar-email/page.tsx` (fora do diff) — não bloqueia por não ser gate obrigatório de PR.
- [x] `.docs/API.md` (novo endpoint + resolução do `⚠ A DEFINIR` de paginação, seção e tabela) e `.docs/ARCHITECTURE.md` (status) atualizados. `.docs/DESIGN_SYSTEM.md` (contrato de `MatchCard`) também resolvido.
- [x] `.adrs/0011-paginacao-offset-limit.md` criado (status `proposto`, pendente de confirmação do responsável — não bloqueia esta spec por ser decisão reversível já recomendada no próprio `API.md`).

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Estratégia de paginação (ADR 0011): offset/limit confirmado? | Afeta o contrato de `GET /api/v1/matches` e a futura spec de descoberta (0008) | Não — decisão reversível, já recomendada em `API.md` antes desta spec | Bruno |
| Rota `/explorar` é o nome definitivo da tela? | Afeta navegação futura (nav inferior, ainda não implementada) | Não — rota isolada, fácil de renomear depois | Bruno |
