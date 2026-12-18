# 0031 — Public explore (listagem sem conta)

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.
> ⚠ Abre uma **exceção à regra de negócio 1** (`BUSINESS.md`: só e-mail verificado acessa as funcionalidades principais) e amplia a superfície de privacidade da listagem. Decisão de Bruno em 2026-12-13, registrada na seção 11.

- **Status:** concluída (2026-12-18). Implementada e mesclada; Bruno fez a verificação manual (janela anônima em 390×844 e 1280×800) e aceitou a ADR 0035.
- **Slug:** public-explore
- **Data:** 2026-12-13
- **Atualizado em:** 2026-12-13
- **Owner:** Bruno Silva
- **Relacionados:** `.specs/0007-*`, `.specs/0008-location-discovery-filters.md` (listagem, filtros, busca de endereço), `.specs/0009-*` (preview anônimo, precedente de exceção pública), `.specs/0016-interactive-map.md` e ADR 0022 (coordenadas aproximadas), `.specs/0003-*` (sessão, `proxy.ts`); `.specs/0030-global-navigation-home.md` (navegação; o anônimo ganha Explorar quando esta spec for entregue); `.docs/BUSINESS.md` (regra 1), `.docs/SECURITY.md` (linhas sobre exceção pública, coordenadas e trilateração), `.docs/API.md`

## 1. Escopo

### Dentro do escopo

- `/explorar` deixa de ser rota protegida: o visitante sem sessão abre a página e vê a **listagem de partidas** em modo lista.
- `GET /api/v1/matches` passa a responder também **sem token**, com os mesmos campos do usuário logado **sem `latitude` e `longitude`** (ver R2).
- `POST /api/v1/matches/search-location` (busca de endereço digitado) passa a responder também sem token (R6).
- O visitante anônimo pode **filtrar** (esporte, nível, faixa de idade, gratuita, vagas, data, dia, horário, ordenação) e **buscar por localização** (GPS do navegador e endereço digitado), com `distanceKm` e filtro de raio.
- **Limite de uso por IP** para a listagem pública e para a busca de endereço, para dificultar raspagem e trilateração (R5, R6).
- Ao clicar em uma partida, o anônimo vai ao login e **volta ao detalhe** depois de entrar (comportamento já existente de `/matches/[id]`).
- Visão **Mapa** indisponível para anônimo, com convite a entrar (R8), porque o mapa depende das coordenadas.
- O item **Explorar** aparece na navegação do anônimo (spec `0030`).
- Atualizar `BUSINESS.md`, `SECURITY.md`, `API.md` e `INFRASTRUCTURE.md`, e registrar uma ADR com a exceção.

### Fora do escopo

- Detalhe público da partida (`GET /api/v1/matches/{id}`, `/matches/[id]` continua exigindo sessão; o preview anônimo da spec `0009` não muda).
- Reservar, lista de espera, chat, mensagens, grupos, avaliações, estatísticas: seguem exigindo conta com e-mail verificado.
- Coordenadas (`latitude`/`longitude`) para anônimo e, por consequência, o mapa interativo para anônimo.
- Indexação em buscadores (a página fica `noindex`; SEO é outra decisão).
- Qualquer mudança para o usuário logado: a resposta e os limites dele permanecem como hoje.
- Cadastro/login e sua UI (specs `0002`–`0004`).

## 2. Contexto

Hoje o visitante precisa criar conta e verificar o e-mail só para saber se existe partida perto dele. O `web/proxy.ts` exige o cookie de sessão em `/explorar`; o `GET /api/v1/matches` exige a policy `EmailVerified`; e `explorar/page.tsx` redireciona o anônimo para `/login?redirect=/explorar`. A regra de negócio 1 do `BUSINESS.md` diz que só quem tem e-mail verificado acessa as funcionalidades principais, e o `SECURITY.md` aceita um risco residual de trilateração justamente porque o endpoint exige conta verificada. A listagem devolve `latitude`/`longitude` a 2 casas (≈ 1 km, ADR 0022) e `distanceKm` a 1 casa. Existe um precedente de exceção pública: `GET /api/v1/matches/{id}/preview` (spec `0009`), anônimo, com 4 campos e rate limit por IP.

A spec `0030` (navegação global) deixou o anônimo sem o item Explorar justamente porque a rota é protegida. Bruno decidiu tornar a listagem pública (2026-12-13).

## 3. Necessidade de negócio

| Item | Descrição |
| --- | --- |
| Usuário/papel afetado | Visitante anônimo (novo), usuário logado (inalterado) |
| Decisão ou ação que muda | O visitante vê partidas reais antes de criar conta; a decisão de cadastrar passa a ocorrer depois de ver valor |
| Resultado esperado | Funil "ver partidas → clicar → criar conta → voltar à partida" |
| Métrica de sucesso | Visitante chega à lista em 1 clique da home e do menu; clicar em uma partida leva ao login e retorna ao detalhe após autenticar (E2E); nenhuma coordenada na resposta anônima (teste de JSON bruto) |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
| --- | --- | --- | --- |
| R1 | `GET /api/v1/matches` responde `200` **sem** cabeçalho `Authorization`, com a listagem (mesmos filtros, paginação e ordenação de hoje) | Must | Given requisição sem token When `GET /api/v1/matches` Then `200` com `items`, `page`, `pageSize`, `totalCount`, `hasNextPage` |
| R2 | Para quem não está autenticado, cada item traz **exatamente** os campos do item do logado (`MatchListItemResponse`) menos `latitude` e `longitude`: `matchId`, `occurrenceId`, `name`, `sportCategoryId`, `competitionLevelId`, `startsAt`, `endsAt`, `isFree`, `pricePerParticipant`, `totalCapacity`, `availableSlots`, `coverImageUrl`, `distanceKm`, `organizerRating` (`{ average, count }`, agregado, sem id), `fromMyGroups` (sempre `false` para anônimo) e `isFeatured`. Nunca organizador (id ou nome), descrição, endereço, rua, CEP, e-mail ou telefone | Must | Given requisição anônima When lê o JSON bruto de um item Then o conjunto de chaves é exatamente a lista acima (sem `latitude`, `longitude`, `organizerId`, `address`, `description`); o teste confere o JSON bruto, como já se faz nos demais endpoints |
| R3 | Usuário **autenticado e verificado** continua recebendo a resposta atual (com `latitude`/`longitude`) | Must | Given token válido de e-mail verificado When `GET /api/v1/matches` Then a resposta é idêntica à de hoje, com coordenadas |
| R4 | Token **presente e inválido ou expirado** responde `401`, nunca a projeção anônima, para o front renovar a sessão; **só a ausência** do cabeçalho vale como anônimo | Must | Given `Authorization: Bearer <expirado>` When `GET /api/v1/matches` Then `401`; Given sem cabeçalho Then `200` anônimo |
| R5 | Rate limit **por IP** na listagem, aplicado **só a requisições anônimas** (o logado segue sem limite dedicado, como hoje), com janela de 1 minuto, `PermitLimit` configurável pela chave `RateLimiting:PublicMatchList:PermitLimit` (valor padrão `60`, menor que o `300` do `MatchPreview`) e sobrescrita em `appsettings.Development.json`; excedido responde `429` | Must | Given o limite configurado em N e N+1 requisições anônimas do mesmo IP em 1 minuto When a (N+1)ª chega Then `429`; Given um usuário logado When faz N+1 requisições Then nenhuma é `429` por esta política; a chave de IP respeita o `ForwardedHeaders` já configurado |
| R6 | A busca de endereço digitado (`POST /api/v1/matches/search-location`) funciona para o anônimo e mantém os mesmos caminhos de falha atuais (`400`, `429`, `503`). O limite continua o da policy `LocationSearch` (`RateLimiting:LocationSearch:PermitLimit`), que já particiona por usuário e, sem usuário, **por IP**; a regra de token do R4 vale aqui também. A localização buscada nunca é persistida nem logada | Must | Given anônimo When busca um endereço Then `200` com o ponto; Given o limite excedido por IP Then `429`; Given token expirado Then `401`; a localização não aparece em log nem em banco |
| R7 | `/explorar` não é mais protegida: `web/proxy.ts` deixa de exigir o cookie nessa rota e a página não redireciona o anônimo para o login | Must | Given anônimo When abre `/explorar` Then vê a lista (sem redirecionar); as demais rotas protegidas continuam redirecionando |
| R8 | Anônimo vê só a visão Lista. A visão Mapa mostra convite a entrar ("Entre para ver o mapa") e não chama o endpoint de mapa | Must | Given anônimo em `/explorar?view=mapa` Then vê o convite com link para `/login?redirect=%2Fexplorar%3Fview%3Dmapa` (query codificada, como o código atual faz) e nenhum mapa; Given logado Then o mapa funciona como hoje |
| R9 | Clicar em um cartão leva ao detalhe; sem sessão, o detalhe redireciona ao login com retorno ao detalhe | Must | Given anônimo na lista When clica em uma partida Then chega a `/login` com `redirect` para `/matches/<id>` e, após entrar, abre o detalhe |
| R10 | GPS e endereço digitado do anônimo ficam só no navegador, como já ocorre para o logado (nunca persistidos no back) | Must | Given anônimo usa GPS When a busca roda Then só `lat`/`lng` vão na query da listagem e nada é gravado no banco; os parâmetros não aparecem em log |
| R11 | A página `/explorar` declara `robots: noindex` | Should | Given `/explorar` anônimo When lê o `<head>` Then há `robots: noindex` (como `page.tsx` é Client Component, o metadado vem de um `layout.tsx` de servidor da rota; decisão do plano) |
| R12 | Estados da página para anônimo: vazio, carregando, erro, rate limit (`429` com mensagem e nova tentativa) e sem localização concedida (cai em lista sem distância) | Must | Cada estado tem texto e `data-testid` verificados em teste de componente |
| R13 | Documentação atualizada: `BUSINESS.md` (exceção à regra 1), `SECURITY.md` (superfície pública, risco de trilateração anônima, decisão), `API.md` (autenticação, projeção anônima, limites), `INFRASTRUCTURE.md` (novas variáveis de rate limit) e uma ADR | Must | Given a spec entregue When revisa os docs Then cada um cita a exceção, os limites e a decisão de Bruno de 2026-12-13 |
| R14 | O item **Explorar** aparece na navegação do anônimo (spec `0030`) | Should | Given anônimo When vê a navegação Then há Explorar apontando para `/explorar` |
| R15 | O parâmetro `fromMyGroups` é ignorado para anônimo (tratado como ausente, nunca `400` nem lista vazia), e o filtro "minha turma" não aparece na página para anônimo | Must | Given anônimo When chama `GET /api/v1/matches?fromMyGroups=true` Then `200` com a mesma lista de sem o parâmetro; Given anônimo na página Then não há o controle de "minha turma" |

## 5. Fluxos e estados

- **Caminho feliz:** visitante abre `/` ou `/explorar` → vê a lista → (opcional) concede GPS ou digita um endereço → filtra → clica numa partida → vai ao login → entra (ou cria conta e confirma o e-mail) → volta ao detalhe da partida.
- **Vazio:** sem partidas para os filtros → mensagem e ação de limpar filtros, com convite a criar conta para organizar.
- **Carregando:** esqueleto da lista, como hoje.
- **Erro:** falha de rede ou `5xx` → mensagem de erro com "Tentar de novo".
- **Sucesso parcial:** GPS negado ou indisponível → lista ordenada por data, sem distância.
- **Cancelamento/retry:** `429` → mensagem "Muitas buscas, tente de novo em instantes" e tentativa manual; sem retry automático agressivo.
- **Sessão expirada de um logado:** `401` → o fluxo normal de renovação (`apiFetch`) refaz a chamada (R4).

## 6. Acceptance Criteria

- [ ] Given sem token When `GET /api/v1/matches` Then `200` e o JSON bruto de cada item tem exatamente as chaves de R2 (sem `latitude`, `longitude`, `organizerId`, `address`, `description`).
- [ ] Given anônimo com `fromMyGroups=true` Then `200` e a mesma lista de sem o parâmetro; a página não mostra o filtro "minha turma".
- [ ] Given token de e-mail verificado When `GET /api/v1/matches` Then a resposta é a de hoje, com coordenadas.
- [ ] Given token expirado ou inválido When `GET /api/v1/matches` Then `401`.
- [ ] Given o mesmo IP anônimo excede o limite When chama a listagem Then `429`; idem para `search-location`; o logado não recebe `429` da política da listagem.
- [ ] Given token expirado em `search-location` Then `401`.
- [ ] Given anônimo When abre `/explorar` Then vê a lista e não é redirecionado; `/perfil`, `/minhas-partidas` e as demais rotas protegidas continuam redirecionando.
- [ ] Given anônimo em `?view=mapa` Then vê o convite a entrar e nenhuma chamada de mapa é feita.
- [ ] Given anônimo clica em uma partida Then vai ao login e, após autenticar, abre o detalhe da partida.
- [ ] Given anônimo busca um endereço Then a localização não é persistida nem logada.
- [ ] Os estados vazio, carregando, erro e `429` existem para anônimo.
- [ ] Os documentos de R13 estão atualizados e a ADR registrada.
- [ ] Testes do back-end (xUnit), do front (Vitest) e E2E em Playwright cobrem anônimo e logado; `dotnet test`, `dotnet format --verify-no-changes`, `npm run lint`, `npm run test`, `npm run build` e `npm run test:e2e` passam.

## 7. O que fazer

1. Tornar `GET /api/v1/matches` acessível sem token, preservando a policy atual para quem envia token, e implementar a projeção anônima (R1–R4).
2. Criar a policy de rate limit por IP da listagem (só anônimo) com a chave `RateLimiting:PublicMatchList:PermitLimit` e sobrescrita em `appsettings.Development.json` (R5); tornar `search-location` acessível a anônimo reaproveitando a policy `LocationSearch` (R6).
3. Remover `/explorar` de `PROTECTED_ROUTE_PREFIXES` e do `matcher` em `web/proxy.ts` (incluindo o tratamento especial `keepMapView`, que deixa de ter uso) e tirar o redirecionamento para o login de `explorar/page.tsx` (R7).
4. Ajustar a página para o anônimo: lista, convite no lugar do mapa, sem o filtro "minha turma", estados e `noindex` via `layout.tsx` de servidor (R8, R11, R12, R15).
5. Garantir que o clique em partida leve ao login com retorno ao detalhe (R9).
6. Habilitar Explorar na navegação do anônimo (R14), conforme o estado da `0030`.
7. Atualizar `BUSINESS.md`, `SECURITY.md`, `API.md`, `INFRASTRUCTURE.md` e registrar a ADR (R13).
8. Escrever os testes (back-end, front, E2E em Playwright) e atualizar os existentes que assumem `/explorar` protegida (lista na seção 9).

## 8. O que não fazer

- Não devolver `latitude`/`longitude`, organizador, descrição, endereço, e-mail ou telefone a anônimo.
- Não tratar token inválido ou expirado como anônimo (R4).
- Não persistir nem logar localização, GPS, endereço buscado, nem a query de lat/lng.
- Não abrir o detalhe da partida, reserva, chat ou qualquer outra rota para anônimo.
- Não alterar a resposta nem os limites do usuário logado.
- Não colocar valor real de limite em código sem chave de configuração.
- Não commitar nem abrir PR com atribuição de IA (regra do projeto).

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
| --- | --- | --- |
| Risco | **Trilateração anônima:** sem conta, qualquer um pode variar `lat`/`lng` e cruzar `distanceKm` (1 casa) para inferir o local de uma partida; o `SECURITY.md` aceitava o risco porque exigia conta verificada. Rate limit por IP é mitigação parcial (IP é trocável) | Limite por IP (R5), sem coordenadas (R2), documentar o risco ampliado e a decisão no `SECURITY.md`/ADR; reavaliar `distanceKm` mais grosseiro para anônimo (seção 11) |
| Risco | Raspagem em massa da lista pública (nomes, datas, preços) | Rate limit por IP, `pageSize` máximo existente, `noindex` |
| Risco | Custo da busca de endereço (Google Geocoding, cota paga) exposta a anônimo | Limite por IP em `search-location` (R6) e teto de gasto/cota diária no Google Cloud (P-4) |
| Risco | IP incorreto atrás de Vercel + Render, o que invalida o limite por IP | Reutilizar o `ForwardedHeaders:ForwardLimit` já documentado (ADR 0009) e testar |
| Risco | Token expirado tratado como anônimo esconderia o erro e degradaria o logado | R4 com teste dedicado |
| Risco | Testes existentes que assumem `/explorar` protegida e vão quebrar: `web/e2e/match-listing.spec.ts` ("visitante sem sessão em /explorar é redirecionado"), `web/tests/explorar.test.tsx` (caso 8, redirect do anônimo), `web/tests/explorar-map.test.tsx` (redirects de anônimo, mapa e lista), `web/tests/proxy-protected-routes.test.ts` (`keepMapView`) e os testes de back-end de listagem que esperem `401` sem token | Reescrevê-los na mesma fatia para o novo comportamento (anônimo vê a lista) |
| Risco | Atrás de CGNAT (operadora móvel) muitos visitantes dividem um IP e consomem o mesmo limite | Valor padrão do limite no plano pensado para isso; só afeta anônimo (o logado particiona por usuário nas políticas que já fazem isso) |
| Risco | Dados de agregados do organizador (`organizerRating`, `isFeatured`) ficam visíveis a anônimo | Aceitável por decisão ("igual ao logado sem coordenadas"): são agregados sem id nem nome do organizador (spec `0021`, `0029`) |
| Dependência | Spec `0030` (navegação), apenas para R14; a ordem de entrega é livre | Quem entrar depois habilita Explorar para anônimo na navegação |
| Dependência | `Policies.EmailVerified`, `ForwardedHeaders`, rate limiting nativo, `apiFetch`, `post-auth-redirect` | Reutilizar sem alterar contrato |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** `dotnet test Fecha11.slnx`, `dotnet format Fecha11.slnx --verify-no-changes`; em `/web`: `npm run lint`, `npm run test`, `npm run build`, `npm run test:e2e`.
- **Evidência esperada:** testes verdes cobrindo R1–R12; JSON bruto anônimo sem as chaves proibidas; `401` para token expirado; `429` para excesso por IP.
- **Comportamento observável:** em janela anônima, `/explorar` mostra partidas sem pedir login; clicar em uma leva ao login e, depois de entrar, de volta à partida.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
| --- | --- | --- | --- |
| Decisão registrada: tornar `/explorar` público (Bruno, 2026-12-13), abrindo exceção à regra 1 do `BUSINESS.md` | Define a spec | Não | Bruno (decidido) |
| Decisão registrada: anônimo recebe os campos do logado **sem coordenadas** (Bruno, 2026-12-13) | Sem mapa para anônimo | Não | Bruno (decidido) |
| Decisão registrada: anônimo pode buscar por GPS e por endereço, com limite por IP (Bruno, 2026-12-13) | Mantém o risco de trilateração, mitigado só em parte | Não | Bruno (decidido) |
| Decisão registrada: limite por IP por minuto, conservador, valor no plano (Bruno, 2026-12-13) | Proteção contra raspagem | Não | Bruno (decidido) |
| Decisão registrada: clique na partida leva ao login e volta ao detalhe; sem detalhe público (Bruno, 2026-12-13) | Funil de cadastro | Não | Bruno (decidido) |
| Decisão registrada: `distanceKm` para anônimo com 1 casa, igual ao logado (Bruno, 2026-12-13) | Mantém o risco de trilateração no nível já aceito | Não | Bruno (decidido) |
| Decisão registrada: limite inicial da listagem pública = 60 requisições por minuto por IP (Bruno, 2026-12-13); a busca de endereço segue o valor atual de `LocationSearch` | Experiência vs. proteção; ajustável por configuração | Não | Bruno (decidido) |
| Premissa: usuário com token válido mas e-mail não verificado não existe (o login já recusa com `email-not-verified`), então o caso não precisa de tratamento próprio | Evita ramo morto | Não | Bruno |
| Premissa: `fromMyGroups` é ignorado para anônimo (em vez de devolver lista vazia, que é o que o caso de uso faria sem pares) | Consistente com "parâmetro inválido vale como ausente" e com a página sem o filtro | Não | Bruno |
| Decisão registrada: `organizerRating`, `isFeatured` e `fromMyGroups` (sempre `false`) permanecem na resposta anônima (Bruno, 2026-12-13) | Mantém o contrato do item estável | Não | Bruno (decidido) |
| Premissa: `/explorar` anônimo fica `noindex` até haver decisão de SEO | Evita indexar a lista | Não | Bruno |
| Premissa: não há tela de referência para o convite do mapa; usa os componentes e tokens existentes | Revisão visual | Não | Bruno |

## 12. Refinamento

| Data | O que mudou | Motivo |
| --- | --- | --- |
| 2026-12-13 | Criação da spec (rascunho) | Decisão de Bruno de tornar `/explorar` público, separada da spec `0030` por mudar regra de acesso e privacidade |
| 2026-12-13 | R2 enumera os 16 campos reais do item (faltavam `organizerRating`, `fromMyGroups`, `isFeatured`); R5 só para anônimo e com chave de configuração; R6 reaproveita `LocationSearch` e herda R4; R8 com link codificado; R11 só na página (metadado via layout); novo R15 (`fromMyGroups` para anônimo); testes que vão quebrar e CGNAT em riscos; passos de implementação ajustados | Auditoria contra `MatchesController`, `ListMatchesUseCase`, `Program.cs` (rate limit, JWT), `proxy.ts`, `explorar/page.tsx` e os testes existentes |
| 2026-12-13 | Respostas de Bruno registradas: `distanceKm` igual ao logado, limite padrão 60/min por IP, campos extras mantidos | Fechar as perguntas abertas da seção 11 |
| 2026-12-13 | Implementação concluída (fatias 1 a 3 do plano) e documentação sincronizada (`BUSINESS`, `SECURITY`, `API`, `INFRASTRUCTURE`, `DESIGN`, `QA`, `TESTING`, ADR 0035 `proposto`, nota na ADR 0034); ressalvas de verificação em `QA.md` ("Testes da spec 0031") | Fechamento da spec |
| 2026-12-18 | Verificação manual concluída e ADR 0035 aceita | Bruno validou e aceitou |
