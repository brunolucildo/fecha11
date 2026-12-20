# QA — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (gates-alvo); o CI real (`.github/workflows/ci.yml`) é a fonte de verdade de execução.
> **Status:** parcialmente implementado — gates 1–6 rodam em CI (`.github/workflows/ci.yml`); gate 7 (arquitetura) ainda não; gate 8 (E2E Playwright) roda localmente
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## Estado atual do baseline

Ainda não há baseline medido de qualidade (cobertura, dívida técnica). `QUALITY.md` só será criado quando houver a primeira medição real (ver `docs-catalog`, regra do catálogo).

## Pré-requisitos

- **Front-end (`/web`):** Node.js (versão em `.nvmrc`, raiz do repositório) + npm. Instalar dependências: `cd web && npm install`.
- **Back-end (`/src`):** .NET SDK 10.0.404 (fixado em `global.json`, raiz do repositório) — `dotnet restore` roda implicitamente em `dotnet build`/`dotnet test`.
- **Banco:** Docker (Docker Desktop no Windows/Mac) para subir o Postgres+PostGIS local via `docker-compose.yml` (raiz do repositório).

## Gates obrigatórios (ordem em que rodam)

Tipos de gate aceitos pelo responsável (rodada de qualidade/operação e de arquitetura, 2026-12-04). Gates 1–6 rodam em todo PR via `.github/workflows/ci.yml` (dois jobs: `front` e `back`); gates 7 e 8 ainda não entram no CI (ver nota abaixo de cada um).

| #   | Gate                               | O que prova                                                                                        | Comando                                                                                                                                                                         | Status                   |
| --- | ---------------------------------- | -------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------ |
| 1   | Lint (front)                       | Código JS/TS segue as regras ESLint/Prettier                                                       | `npm run lint` (em `/web`)                                                                                                                                                      | Rodando em CI            |
| 2   | Analisadores (back)                | Código C# segue os analisadores padrão do .NET                                                     | `dotnet format Fecha11.slnx --verify-no-changes` (em `/src`)                                                                                                                    | Rodando em CI            |
| 3   | Build (front)                      | Front-end compila sem erro                                                                         | `npm run build` (em `/web`)                                                                                                                                                     | Rodando em CI            |
| 4   | Build (back)                       | Back-end compila sem erro                                                                          | `dotnet build Fecha11.slnx` (em `/src`)                                                                                                                                         | Rodando em CI            |
| 5   | Testes unitários/integração (back) | Regras de negócio críticas (reservas, capacidade, waitlist, aprovação) estão corretas              | `dotnet test Fecha11.slnx` (em `/src`; precisa do Postgres — service container em CI, `docker compose up -d` localmente)                                                        | Rodando em CI            |
| 6   | Testes unitários (front)           | Componentes e lógica de UI estão corretos                                                          | `npm run test` (em `/web`; Vitest — não inclui `web/e2e/**`)                                                                                                                    | Rodando em CI            |
| 7   | Verificação de arquitetura         | Nenhum módulo acessa `DbContext`/entidade interna de outro módulo (regra de `ARCHITECTURE.md`)     | ⚠ A DEFINIR: comando do NetArchTest — ainda não implementado, por isso não entra em `.github/workflows/ci.yml` (deixado de fora de propósito, não é lacuna escondida)           | Alvo                     |
| 8   | E2E (Playwright)                   | Jornadas críticas (cadastro → login → descoberta → reserva → aprovação) funcionam de ponta a ponta | `npx playwright test` (em `/web`, `playwright.config.ts` sobe front+back via `webServer`) — existe e roda localmente desde a Fatia 3, mas não faz parte do workflow de CI de PR | Existe, fora do CI de PR |

Todo PR roda os gates 1–7 antes de poder ser mesclado — na prática hoje só 1–6 estão implementados e são esses que `.github/workflows/ci.yml` executa; o gate 7 entra quando o NetArchTest for implementado. O gate 8 (Playwright) roda nas jornadas críticas antes do deploy em produção, não em todo PR (decidido, rodada de qualidade/operação).

## Como subir o ambiente

1. Clonar o repositório.
2. Subir o banco local: `docker compose up -d` (raiz do repositório) — sobe Postgres+PostGIS (`postgis/postgis:17-3.5`) em `localhost:5432`, banco `fecha11_dev` (ver `docker-compose.yml`).
3. Front-end: `cd web && npm install && npm run dev` (sobe em `http://localhost:3000`). `npm install` também ativa o hook de pre-commit: o script `prepare` de `web/package.json` roda `git config core.hooksPath .husky`, apontando o Git para `.husky/pre-commit`.
4. Back-end:
   - `cd src && dotnet tool restore` (restaura o `dotnet-ef`, ferramenta local declarada em `src/dotnet-tools.json` — sem este passo, `dotnet ef` falha).
   - Configurar a connection string local (a partir de `src/`): `dotnet user-secrets set "ConnectionStrings:Fecha11Db" "Host=localhost;Port=5432;Database=fecha11_dev;Username=fecha11;Password=fecha11_dev_only" --project Api`.
   - `dotnet run --project Api` (sobe em `http://localhost:5047`, perfil `http` de `launchSettings.json`).
5. Primeira vez (ou após mudança de schema): aplicar as migrations, a partir de `src/` — `dotnet ef database update --project Api`.

A connection string de desenvolvimento usa as mesmas credenciais do `docker-compose.yml` (`fecha11`/`fecha11_dev_only` — documentadas, não são segredo real, `.docs/RULES.md` seção 3) e é lida de `dotnet user-secrets` localmente ou da variável de ambiente `ConnectionStrings__Fecha11Db` (usada em CI, onde não há user-secrets).

**Desde a spec `0002-user-registration-email-verification`:** em `Development` (padrão local e dos testes), `RESEND_API_KEY`/`FRONTEND_URL` não precisam ser configuradas — o host usa um sender de e-mail fake em memória e `FRONTEND_URL` cai no default `http://localhost:3000` (`appsettings.Development.json`). Fora de `Development`, `RESEND_API_KEY` é obrigatória: sua ausência faz o host falhar ao subir (fail-fast, de propósito — ver `.adrs/0008-identity-e-persistencia-entre-modulos.md` e `.docs/INTEGRATIONS.md`). `Hangfire:StartServer` (bool, default `true`) controla se o servidor de polling do Hangfire sobe junto do host; os testes de integração do back sobrescrevem para `false` para não deixar o polling rodando durante a suíte.

## Checklist manual

Adaptado ao tipo de projeto (app web responsivo + PWA — todos os itens abaixo se aplicam):

- [ ] Responsividade: layout funciona em largura de celular (~400px) até desktop.
- [ ] Navegação por teclado: foco visível, ordem de tabulação lógica, nenhuma ação só por mouse.
- [ ] Estados: vazio, carregando, erro e sucesso estão cobertos nas telas principais (descoberta, detalhes da partida, minhas partidas).
- [ ] Console do navegador sem erro/warning não tratado.
- [ ] Tema claro e tema escuro, ambos legíveis e com contraste adequado (WCAG AA).
- [ ] PWA: manifest válido, instalável, ícones corretos.

## Dívidas de QA conhecidas

- Gate 7 (verificação de arquitetura via NetArchTest) ainda não existe — não entra no CI até ser implementado.
- Avisos `NU1902`/`NU1903` no restore do back-end — não bloqueantes. Os do `System.Security.Cryptography.Pkcs` 9.0.0 (registrados desde a Fatia 2) **saíram**: o `Api.csproj` referencia a 10.0.15. Em 2026-12-18 o `dotnet restore Fecha11.slnx` ainda emite outros 9 avisos: `Newtonsoft.Json` 11.0.1 (transitiva, Notifications/Subscriptions, `NU1903`), `Microsoft.Bcl.Cryptography` 10.0.2 (`NU1903`), `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.0 (`NU1902`) e `Microsoft.Extensions.Identity.Core` 10.0.0 (`NU1902`/`NU1903`).
- `ListMatchesUseCase.cs` (~L305) calcula `(page - 1) * pageSize` em `int`: com `page` próximo de `int.MaxValue` estoura, gera offset negativo e `500` no Postgres. Pré-existente (0008); a 0011 corrigiu o mesmo problema só em `ListReservationsUseCase`.
- `dotnet format Fecha11.slnx --verify-no-changes` aponta 5 erros `WHITESPACE` em `src/Api/Program.cs:191-195` (eram 172-176; a linha andou com edições posteriores), **pré-existentes na `main`** (confirmado em worktree limpo, ambiente local; reconfirmado em 2026-12-18 com `dotnet format --verify-no-changes`); não introduzidos pela spec 0009.
- Flake do E2E `confirmar-email` ("link inválido") sob execução repetida/paralela da suíte completa, em specs que passam pelo fluxo de confirmação (match-creation, match-discovery-filters, match-listing, register); todos passam isolados. Em dev (`next dev`, StrictMode) o `useEffect` de `confirmar-email` dispara `POST confirm-email` duas vezes (a 1ª abortada pelo cleanup, confirmado por contagem de requisições em 5 rodadas; a 2ª deu 200 em todas). A corrida em que a 2ª chamada recebe "inválido" depois de a 1ª já ter consumido o token é a explicação provável, mas **não foi reproduzida** nessas rodadas. Ocorre também em specs sequenciais (`--workers=1`), inclusive no E2E `match-post-auth-redirect` (spec 0009); só em dev, não em produção. Pré-existente da spec 0002, reproduzido na `main` limpa. Sugestão: guarda por `useRef` no efeito.
- 2 testes de `MatchListingTests` falham no banco `fecha11_dev` quando há muitas partidas futuras residuais de execuções antigas; passam em banco vazio. Pré-existente, não é regressão da 0009.
- **Observação do ambiente local (spec 0038), não do CI:** em bancos locais com centenas de partidas antigas (`fecha11_dev`, ~470 partidas) há falhas pré-existentes de listagem, porque os dados semeados pelos testes não caem na primeira página: 7 testes de back-end de listagem (mesmo grupo da dívida de `MatchListingTests` acima) e os E2E `web/e2e/interactive-map.spec.ts:163` e `web/e2e/public-explore.spec.ts:224`. Em banco de teste vazio e dedicado passam. Não são regressão da 0038.
- Aviso intermitente de dev do Next: `Invariant: Route "/matches/[id]" did not produce a static shell` — ruído conhecido (`npm run build` e `next start` passam; origem em `dynamic-rendering-validation.js` do próprio Next). Revisitar se aparecer no build. **Spec 0010:** o aviso também apareceu nas rodadas de E2E da spec 0010 (`reservation-request`, `match-details`); **não foi verificado** se é pré-existente nesse cenário além do registro da 0009 acima.
- Flake `confirmar-email` (acima) voltou a derrubar 3 testes por rodada na suíte E2E **completa** da spec 0010, em specs diferentes a cada rodada; os specs `reservation-request` + `match-details` passam (12/12) rodados isoladamente. A suíte E2E completa, portanto, não ficou verde nessa spec por causa dessa flake pré-existente.

## Testes da spec 0010 (reserva, capacidade, vagas reais)

Back-end (xUnit, Postgres real; rodar em banco vazio, ver dívida de `MatchListingTests` acima):

| Arquivo (`src/Tests/Fecha11.Api.Tests`)         | O que prova                                                                                                                                                                                                                                                                                 |
| ----------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Matches/MatchReservationPersistenceTests.cs`   | criar partida cria 1 reserva `Confirmed` e `ConfirmedCount = 1`; `CHECK` rejeita contador fora da faixa; índice único parcial (duplicata ativa recusada, nova reserva permitida após `Cancelled`); backfill idempotente (SQL executado 2x); contador = contagem real (R14)                  |
| `Reservations/ReservationAgeRulesTests.cs`      | regra de idade (aniversário, fuso America/Sao_Paulo, data da ocorrência, sem data de nascimento)                                                                                                                                                                                            |
| `Matches/RequestReservationTests.cs`            | `POST .../reservations`: automático com vaga, manual pendente sem consumir vaga, lotada, fora da faixa, `birth-date-required`, duplicada, cancelada/encerrada, ids trocados (`404`), `401`/`403`                                                                                            |
| `Matches/RequestReservationConcurrencyTests.cs` | concorrência real: 2 usuários na última vaga (50 repetições, exatamente 1 `Confirmed`), 20 usuários para 5 vagas, mesmo usuário 5x (1 linha, resto `already-reserved`, nunca `occurrence-full`, nenhum 500), cancelamento e mudança de `ApprovalMode` enquanto a solicitação espera a trava |
| `Matches/MatchReservedSlotsTests.cs`            | `availableSlots` real (confirmadas e pendentes mistas), filtro/ordenação por disponibilidade, `address` só para `Confirmed`/organizador (JSON bruto sem rua/CEP para os demais; coordenadas nunca), `myReservationStatus`, `PATCH` com `capacity-below-confirmed`/`match-frozen`            |

Front-end: Vitest `web/tests/match-details.test.tsx` (estados do botão, mensagem por erro, faixa confirmada/pendente, endereço só com confirmada, retry sem duplicar); Playwright `web/e2e/reservation-request.spec.ts` (automático, manual, lotada, fora da faixa, dois usuários em contextos separados disputando a última vaga: um `201` e um `409`, contador = linhas no banco) e `web/e2e/match-details.spec.ts` (ajustado: o organizador agora vê o próprio endereço).

Comandos: `dotnet test Fecha11.slnx` (em `/src`), `npm run test` e `npx playwright test reservation-request match-details` (em `/web`). Limite conhecido: a rodada negativa local ("sem a trava a corrida aparece") foi planejada e **não foi executada**; a serialização é provada pelo teste determinístico em que uma conexão externa segura a trava, não pela detecção probabilística de corrida nas repetições.

**Manual (checklist da spec):** duas abas com usuários diferentes disputando a última vaga de uma partida automática.

## Testes da spec 0011 (revisão manual, cancelamento e remoção de reservas)

Back-end (xUnit, Postgres real; rodar em banco vazio e nunca em `fecha11_dev`; último resultado em banco vazio: 493 aprovados, 0 falhas, `dotnet format` só com os 5 `WHITESPACE` pré-existentes de `Program.cs`): Na 0012 (final): 559 aprovados, 0 falhas; `dotnet format` sem nenhum `WHITESPACE` (os 5 antigos de `Program.cs` não reapareceram após a edição do CORS; causa não investigada). Com a 5432 ocupada por container alheio, exporte também `FECHA11_TEST_DB_CONNECTION` (usado por `PostgisConnectionTests`) junto com `ConnectionStrings__Fecha11Db`.

| Arquivo (`src/Tests/Fecha11.Api.Tests`)                  | O que prova                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| -------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `Reservations/ReviewReservationTests.cs`                 | aprovar (consome 1 vaga) e rejeitar (não toca o contador); `401`/`403 email-not-verified`; `404 reservation-not-found` (inexistente, de outra ocorrência ou de outra partida); `403 not-organizer` (inclui o solicitante sobre a própria reserva); `409 reservation-not-pending` para todo estado não pendente; aprovar duas vezes = `200` e depois `409`, contando uma vez; ordem `not-pending` antes de `occurrence-closed`; `409 occurrence-closed`; `409 occurrence-full` mantendo `Pending`; idade revalidada (`422`) com rejeitar ainda permitido; `birth-date-required`; pendente de partida que virou automática continua aprovável; organizador aprova a própria pendente; respostas só com `reservationId` e `status`                                                                                                                                                                                                                                                        |
| `Reservations/ReviewReservationConcurrencyTests.cs`      | concorrência real: duas aprovações na última vaga (exatamente uma `Confirmed` e uma `occurrence-full`, 20 repetições), mesma reserva aprovada duas vezes, aprovar × rejeitar; teste determinístico em que uma conexão externa segura o lock e as duas aprovações enfileiradas serializam                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| `Reservations/CancelRemoveReservationTests.cs`           | cancelar `Pending` (contador intacto) e `Confirmed` (devolve vaga e sobe `availableSlots`); organizador cancela a própria; cancelar já `Cancelled` é `200` idempotente sem tocar o contador; `Rejected`/`Removed` = `409 reservation-not-active`; `occurrence-closed` (premissa P-A); `403 not-reservation-owner` antes de idempotência e estado; remover (`Confirmed` de outro; `cannot-remove-organizer`, `reservation-not-confirmed`, `occurrence-closed`, `not-organizer`, `404`, `401`/`403`); **divergência forçada (`ConfirmedCount = 0` com linha `Confirmed`) = `500` com estado intacto**; efeitos colaterais (primeira confirmação de outro congela o `PATCH` e remover/cancelar a última descongela; removido ou que cancelou perde o `address`; organizador que cancela mantém endereço e `PATCH` livre; organizador cancela, pede de novo em manual e aprova a si mesmo); premissa P-E (rejeitado/removido pede de novo: `Confirmed` no automático, `Pending` no manual) |
| `Reservations/CancelRemoveConcurrencyTests.cs`           | dois cancelamentos simultâneos da mesma `Confirmed` (um único decremento), duas remoções simultâneas (`200` e `409`), cancelar × aprovar, cancelar × remover, cancelar × novo pedido do mesmo usuário (invariante e no máximo uma ativa), mais dois testes determinísticos com conexão externa segurando o lock                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `Reservations/ListReservationsTests.cs`                  | `401`/`403`; `404` antes de `403`; só organizador; `status` padrão `Pending`, `Confirmed` com `isOrganizer: true` no organizador, `400` para status inválido; ordem por `createdAt` e depois `Id`; paginação (padrão 20, teto 50, `hasNextPage`) e normalização de `page`/`pageSize` inválidos; lista vazia `200`; leitura com ocorrência passada e partida cancelada; `displayName` formatado e `"Participante"` de fallback; `createdAt` é o do pedido; JSON bruto só com os cinco campos                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `Reservations/ReservationSlotsAfterCancelRemoveTests.cs` | `availableSlots` sobe na listagem e nos detalhes depois de cancelar e depois de remover                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                |
| `Matches/MatchDetailsReservationStateTests.cs`           | `isOrganizer`, `myReservationId` e `myLastOutcome` por papel e estado (sem reserva, `Pending`, `Confirmed`, `Rejected`, `Removed`, `Cancelled` = `null`, rejeitado que pediu de novo, mais recente `Cancelled` sobre `Rejected` antigo, organizador que cancela); cada usuário vê só os próprios valores; JSON bruto sem `userId`/`OrganizerId`. `Matches/MatchDetailsTests.cs` foi ajustado ao conjunto exato de campos novo                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| `Reservations/ReviewVsMatchChangesConcurrencyTests.cs`   | serialização determinística (conexão externa segura o lock da ocorrência): rejeitar × cancelar a partida e aprovar × edição da faixa etária, os dois casos em que o lock é o único guarda; qualquer vencedor deixa estado coerente e sem 5xx                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `Reservations/ListReservationsPageLimitTests.cs`         | `page` acima de 10.000 (inclusive `int.MaxValue`) vira a página 10.000 sem `500`; `page` 0/negativo normalizado                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `Users/UserDisplayNameLookupTests.cs`                    | `GetDisplayNamesAsync`: uma entrada por id distinto, nome formatado ou `null`, coleção vazia sem erro                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                  |

Front-end: Vitest `web/tests/match-details-reservation-review.test.tsx` (painel do organizador: estados, abas, "Carregar mais", confirmação de remoção, erro por código, vazio, loading/erro da lista com "Tentar novamente", anti-duplo-clique, recarga em `409`; botão "Cancelar vaga" do participante com confirmação, escondido com a ocorrência encerrada ou sem `myReservationId`; aviso de `myLastOutcome`; contrato antigo sem os campos novos não quebra a tela) e `web/tests/match-details.test.tsx` (ajustado aos campos novos); último registro: 24 arquivos, 292 testes, lint, `tsc` e build limpos. Playwright `web/e2e/reservation-review.spec.ts`, **sequencial** (organizador aprova e o solicitante vê "Vaga confirmada" com endereço; rejeita e o solicitante vê o aviso; participante cancela e a vaga reaparece em `availableSlots`; organizador remove e o removido vê o aviso; aprovar com a partida cheia mostra "Time completo" e mantém o pedido pendente). Disputa concorrente não tem E2E pela UI; fica nos testes de integração.

Comandos: `dotnet test Fecha11.slnx` (em `/src`), `npm run test` e `npx playwright test reservation-review` (em `/web`).

**Dívidas e limites desta spec:**

- **E2E da 0011 não foi reexecutado na porta oficial 3000:** a porta estava ocupada por um processo alheio (`bun`, projeto não relacionado), e `playwright.config.ts` e os specs fixam `localhost:3000`. O Tester rodou os E2E numa cópia temporária em outra porta (removida; specs commitados intactos): `reservation-review` 5/5, `reservation-request` 6/6, `match-details` 6/6; na suíte completa, 27 passaram, 4 falharam (3 na flake `confirmar-email` abaixo; `health.spec` por causa da configuração temporária de porta) e 10 não rodaram. A rodada oficial na porta 3000 segue pendente.
- **Dívida: parametrizar `baseURL`/porta** do Playwright (e dos specs, que hoje têm `localhost:3000` fixo) por variável de ambiente, para rodar E2E sem depender da porta 3000 livre. **Resolvida na spec 0012** (`E2E_WEB_PORT`, ver abaixo e `web/e2e/README.md`).
- **Limite do teste negativo da trava (igual à 0010):** a rodada local "sem a trava a corrida aparece" **não foi executada**; as repetições (20) não provam por si só que uma corrida seria detectada, e quem prova a serialização são os testes determinísticos com conexão externa segurando o lock.
- **Flake `confirmar-email`** (ver acima) continua derrubando testes na suíte E2E completa; pré-existente, não relacionada.
- **P-B sem teste dedicado de "cancelar a partida mantém as pendentes":** só `ListReservationsTests` afirma que a `Pending` continua listada com a partida cancelada; aprovar/rejeitar nesse caso são cobertos por `occurrence-closed`.
- **Sem `lock_timeout`** (herdado da 0010): conexões esperam a trava indefinidamente sob disputa forte.

## Testes da spec 0012 (Minhas Partidas)

Cobertura: `MyReservationsTests` (38) e `MyMatchesTests` (26) no back; Vitest `minhas-partidas*.test.tsx` e `match-details-pedidos-hash.test.tsx` (30 novos) no front; E2E Playwright `web/e2e/my-matches.spec.ts`. Detalhe em `TESTING.md`.

- **Resultado da implementação:** back 557 testes verdes; Vitest 326 verdes; lint, `tsc` e build ok; E2E 47/47 verdes rodados por arquivo.
- **E2E em porta configurável (`E2E_WEB_PORT`):** `web/playwright.config.ts` lê `E2E_WEB_PORT` (padrão `3000`) e propaga a porta em `baseURL`, `webServer`, `next dev -p`, `FRONTEND_URL`/`SITE_URL`/`NEXT_PUBLIC_API_URL` e nos specs; o back usa `FRONTEND_URL` no CORS de desenvolvimento (`src/Api/Program.cs`, normalizado sem `/` final; `*` ignorado). `/minhas-partidas` está protegida também no `web/proxy.ts`. Isso **resolve** a dívida de parametrizar a porta registrada na 0011. Uso e cuidados em `web/e2e/README.md`. Nunca encerrar processo alheio na porta; antes do E2E, confirmar que a porta responde o Fecha11 e a 5047 responde `/api/v1/health`.
- **Postgres do E2E em outra porta:** com a 5432 ocupada por container alheio, o E2E da 0012 usou um Postgres temporário na 5440. Banco de teste sempre vazio (`TRUNCATE "AspNetUsers" CASCADE`, só no banco de teste) antes de cada `dotnet test` se um E2E tiver rodado.
- **Aviso: `/minhas-partidas` foi coberta** por Vitest e E2E (criar partida, solicitar vaga com outro usuário, ver nas seções, aprovar e ver mudar, navegar para detalhes/`#pedidos`); o item "minhas partidas" do checklist manual deve ser conferido contra a tela real.
- **Flake `confirmar-email`** (acima) segue derrubando testes na suíte E2E completa em paralelo/serial; pré-existente, não relacionada (cada arquivo passa isolado).

**Dívidas e limites desta spec:**

- **Teto de 1.000 reservas** lidas por requisição em `/me/reservations` (ADR 0015): a fronteira do teto e o `LogWarning` **não** têm teste automatizado; usuário acima do teto vê a lista sem as reservas mais antigas.
- **Fronteira `StartsAt == agora`** (conta como passada) sem teste dedicado.
- **Scan sequencial por `UserId`** em `MatchReservations` (sem índice dedicado): aceito no MVP; ver `DATA.md`.
- **Navegação inferior do `DESIGN.md`: dívida resolvida pela spec 0030** (barra inferior e superior globais, com Mensagens no lugar de Mapa); os links em `/perfil` e no cabeçalho de `/explorar` permanecem.
- **Copy da tela** escrita pelo Dev e não conferida contra o `BRAND.md` (ADR 0015).

## Testes da spec 0013 (recorrência na criação da partida)

Cobertura: back-end `Matches/RecurrenceScheduleTests.cs` (função pura, sem banco), `Matches/MatchRecurrenceCreationTests.cs` e `Matches/MatchSeriesTests.cs` (integração, Postgres real); front-end Vitest `web/tests/{recurrence.test.ts,criar-partida-recorrencia.test.tsx,match-details-occurrences.test.tsx}` mais ajustes em `match-card-link`, `match-details-reservation-review`, `match-preview-metadata` e `minhas-partidas`; E2E Playwright `web/e2e/match-series.spec.ts` (e ajustes em `match-details.spec.ts` e `my-matches.spec.ts`). O que cada arquivo prova e o que não cobre: `TESTING.md`.

- **Resultado da implementação:** back 651 testes verdes (63 novos na fatia 1 e 30 na fatia 2, mais ajustes justificados em `MyReservationsTests`/`MatchDetailsTests`; a variante "falha no INSERT de `Matches`" do teste de atomicidade foi removida por ser o primeiro comando); Vitest 406 verdes; lint, `tsc` e build ok; `dotnet format --verify-no-changes` só com os 5 `WHITESPACE` pré-existentes de `Program.cs`; E2E 55 testes em 14 arquivos (inclui `match-series`, 8), rodados por arquivo. Revisão final do Advisor: APROVADO COM AJUSTES, aplicados.
- **Comandos:** `dotnet test Fecha11.slnx` (em `/src`; `--filter "FullyQualifiedName~Recurrence|FullyQualifiedName~MatchSeries"` roda só os da 0013), `npm run test` (em `/web`) e, por arquivo, `npx playwright test match-series` (e `match-details`, `my-matches`, `match-creation`).
- **Banco de teste:** sempre vazio e dedicado (nunca `fecha11_dev`); depois de uma rodada de E2E, `TRUNCATE "AspNetUsers" CASCADE` só no banco de teste antes do próximo `dotnet test`.
- **Postgres temporário quando a 5432 estiver ocupada por container alheio:** subir um Postgres+PostGIS em outra porta (a fatia 3 usou a 5440) e apontar a API (`ConnectionStrings__Fecha11Db`) e os testes de integração (`FECHA11_TEST_DB_CONNECTION`) para ele; processo ou container alheio nunca é encerrado. O E2E também pode precisar de `E2E_WEB_PORT` (ver `web/e2e/README.md`).
- **E2E por arquivo e fuso:** `match-series.spec.ts` usa `test.use({ timezoneId: "America/Sao_Paulo" })` (a prévia e as datas exibidas dependem do fuso; o back é fixo em -03:00) e roda em série. Rodar cada arquivo isolado por causa do flake de `confirmar-email` (acima). Anônimo em `?occurrenceId=` inexistente vai ao login antes do `404` (comportamento existente de `/matches/*`; o E2E reflete isso).

**Dívidas e limites desta spec:**

- **Atomicidade da criação:** testada com `MaxBatchSize(1)` só no teste (o EF envia vários comandos numa transação real) e interceptor que falha no INSERT de `MatchLocations`(1º), `MatchOccurrences`(1º) e `MatchReservations`(5º): comandos anteriores já rodaram e nada persiste. Não cobre queda de conexão no meio do commit. Em produção o EF agrupa os INSERTs (batch padrão), o que não altera a atomicidade.
- **Mensal com duração de 28 dias** (piso do intervalo mínimo) **sem teste dedicado**.
- **Reset de estado ao trocar de data** (`key={occurrenceId}` em `MatchDetailsView` e no painel do organizador) é provado só no E2E, não em Vitest.
- **Prévia do front** (`web/lib/recurrence.ts`) é uma réplica do cálculo do back só para exibição; não há teste de contrato que compare as duas.
- **`/me/reservations` sem reservas do organizador (P-6):** `isOrganizer` segue no contrato, sempre `false`; o selo "Você organiza" das participações deixou de existir (testes da 0012 invertidos com justificativa). A ocultação melhora "Confirmadas", mas o descarte é em memória após o `Take(ReadCap+1)`: essas reservas ainda ocupam o teto de 1.000 (cerca de 20 séries de 52 datas empurram participações reais antigas e disparam o `LogWarning`). Dívida ligada ao ADR 0015 item 4; evolução: filtrar no SQL por `OccurrenceId` via contrato em `Shared`.
- **Observações da revisão final:** série de 52 datas vira 52 cards seguidos em `/explorar` (agrupar no feed é futuro); o erro "nenhum ou ambos os limites" vai sempre para `RecurrenceEndDate` (invisível se o campo estiver oculto; hoje o `required` previne); erros de recorrência só aparecem depois dos demais campos válidos (duas rodadas); detalhes/preview carregam até 52 ocorrências inteiras (projeção possível).
- **Copy** do formulário e do seletor "Datas da partida" escrita pelo Dev e não conferida contra o `BRAND.md` (ADR 0016).
- **Checklist manual:** criar uma série semanal pela UI, abrir a 2ª data pelo card e conferir que reservar nela não muda as demais (conferir contra a tela real; não substituível pelo E2E).

## Testes da spec 0014 (edição e cancelamento por ocorrência e por série)

Cobertura (detalhe em `TESTING.md`): back-end `Matches/MatchOccurrenceEditCancelTests.cs`, `MatchOccurrenceConcurrencyTests.cs`, `MatchSeriesEditCancelTests.cs`, `MatchSeriesConcurrencyTests.cs` (integração, Postgres real) e `MatchSeriesTests.cs` reescrito (guarda `series-scope-required`), mais ajustes em `MatchDetailsTests.cs` e `MatchLocationDiscoveryTests.cs`; front-end Vitest `web/tests/{organizer-match-actions,match-details-organizer-actions,edit-occurrence-form,edit-series-form,editar-partida-view,match-series-edit,match-schedule}*`; E2E Playwright `web/e2e/match-occurrence-edit.spec.ts`. ADR 0017 (aceito).

- **Resultado da implementação:** código e testes concluídos; os números finais de testes, gates e E2E são registrados no plano `.plans/0014-match-occurrence-independent-editing-plan.md` (esta seção não repete contagens para não divergir).
- **Comandos:** `dotnet test Fecha11.slnx` (em `/src`; `--filter "FullyQualifiedName~MatchOccurrence|FullyQualifiedName~MatchSeries"` roda só os da 0014), `npm run test` (em `/web`) e, por arquivo, `npx playwright test match-occurrence-edit` (e `match-series`, `match-details`, `match-creation`, `reservation-review`).
- **Postgres temporário na 5440 quando a 5432 estiver ocupada por container alheio:** subir um Postgres+PostGIS em outra porta (a 0014 usou a 5440) e apontar a API (`ConnectionStrings__Fecha11Db`) e os testes de integração (`FECHA11_TEST_DB_CONNECTION`) para ele; banco de teste sempre vazio e dedicado (nunca `fecha11_dev`); depois de uma rodada de E2E, `TRUNCATE "AspNetUsers" CASCADE` só no banco de teste antes do próximo `dotnet test`; processo ou container alheio nunca é encerrado. O E2E também pode precisar de `E2E_WEB_PORT` (ver `web/e2e/README.md`).
- **E2E por arquivo e fuso:** `match-occurrence-edit.spec.ts` cobre (i) editar só a 2ª data, (ii) editar a série toda pelo resumo do `dryRun`, (iii) série mista com `match-frozen` e capacidade abaixo dos confirmados, (iv) cancelar só a 2ª data e (v) cancelar a série pelo resumo do `dryRun`. Rodar cada arquivo isolado por causa do flake de `confirmar-email` (acima).
- **Checklist manual:** abrir uma série, editar só a 2ª data e conferir que as outras não mudam; editar a série com e sem jogador confirmado; cancelar uma data e a série pela barra do organizador (conferir contra a tela real; não substituível pelo E2E).

**Dívidas e limites desta spec:**

- **Override por ocorrência (preço, aprovação, local, nome, idade) não existe:** editar uma data isolada só muda início, fim, capacidade e mínimo; o resto só "toda a série" (B1 opção A, ADR 0017). Spec futura, exige migration.
- **Notificação aos afetados por edição/cancelamento:** entregue pela spec 0018 (in-app; ver "Testes da spec 0018" abaixo): cancelar partida/ocorrência/série notifica `Confirmed`/`Pending`; editar notifica só quando `description`/`additionalInstructions` mudam (P-3). O e-mail foi entregue depois pela spec 0019 (inclusive para `WaitlistInvited`; só chat, mensagem direta e falha de pagamento da assinatura não enviam e-mail).
- **"Ficou de fora" só na resposta** (P-8): a lista não é persistida; fechar a tela a perde.
- **Edição de data isolada sem checagem contra as irmãs:** é possível sobrepor ou reordenar datas da mesma partida.
- **`concurrent-modification` sem teste determinístico:** a corrida endereço/coordenadas (A3) só tem o caminho de código; não há teste que a provoque.
- **Mudança de categoria/nível congelados sem teste dedicado** de ponta a ponta (os campos congelados são cobertos por teste parametrizado, não cada um com cenário próprio de UI).
- **Teto de 52 no lock em lote sem teste:** o lote nunca foi exercitado com 52 ocorrências sob concorrência.
- **Sem `lock_timeout`** (herdado): disputa forte segura conexões do pool.
- **Campos compartilhados alterados na série aparecem nas datas já realizadas** (limite aceito pelo responsável).
- **Reservas de data cancelada permanecem** (`Pending`/`Confirmed`), lidas como `MatchCancelled`; sem rejeição em massa (ADR 0014 P-B).
- **Copy** da barra do organizador, do resumo do `dryRun` e dos formulários escrita pelo Dev e não conferida contra o `BRAND.md` (ADR 0017).

## Testes da spec 0017 (lista de espera)

Cobertura (detalhe em `TESTING.md`): back-end `Reservations/WaitlistTests.cs` (integração, Postgres real: entrar, fila FIFO, ordem das checagens, convidar, sair, regressões de `Request` e de detalhes) e `Reservations/WaitlistConcurrencyTests.cs` (concorrência); front-end Vitest em `web/tests/match-details.test.tsx` e no teste do painel do organizador e E2E Playwright da lista de espera em `web/e2e/` (ver o plano `.plans/0017-match-waitlist-plan.md` para os arquivos finais e as contagens).

- **Resultado da implementação:** código e testes concluídos; os números finais de testes, gates e E2E são registrados no plano `.plans/0017-match-waitlist-plan.md`.
- **Comandos:** `dotnet test Fecha11.slnx` (em `/src`; `--filter "FullyQualifiedName~Waitlist"` roda só os da 0017), `npm run test` (em `/web`) e, por arquivo, `npx playwright test <arquivo>` (em `/web`; o E2E da fila roda por arquivo por causa do flake `confirmar-email`).
- **Postgres temporário na 5440 quando a 5432 estiver ocupada por container alheio:** subir um Postgres+PostGIS em outra porta e apontar a API (`ConnectionStrings__Fecha11Db`) e os testes de integração (`FECHA11_TEST_DB_CONNECTION`) para ele; banco de teste sempre vazio e dedicado, nunca `fecha11_dev`.
- **Checklist manual:** lotar uma partida, entrar na espera com outro usuário, liberar uma vaga (cancelar um confirmado), convidar pelo painel e conferir o convidado em "Minhas Participações" e que sair da fila não altera o contador.

**Dívidas e limites desta spec:**

- **Índice único parcial sem `Waitlisted`:** a unicidade da espera por usuário e ocorrência depende da checagem sob o lock (todas as escritas em reservas de ocorrências existentes passam por ele; exceções seguras: `OrganizerReservationInitializer`, só na criação da partida com ocorrência nova e `Confirmed` do organizador, e `MatchReservationBackfill`, só na migration, `Confirmed`; coberta por `entrar x entrar`); incluir `Waitlisted` no filtro do índice (migration) é a evolução prevista, com gatilho verificável: qualquer código novo que grave `MatchReservation` sem o lock da ocorrência ou grave `Waitlisted` fora de `JoinWaitlistUseCase` (ADR 0018).
- **Ocorrência encerrada:** a pessoa na fila não tem como sair pela interface (a API permite; P-3). Dívida de foco: ao abrir a confirmação de sair, o botão é desmontado e o foco vai para o body (mesmo padrão de "Cancelar vaga").
- **Notificação do convite:** o convidado recebe notificação in-app `WaitlistInvited` (spec 0018, R8); entrar e sair da fila não notificam, **nem quando abre vaga** (não há promoção nem aviso à fila). O e-mail do convite segue o outbox da spec 0019 (`QA.md`, "Testes da spec 0019").
- **Sem limite de tamanho da fila nem posição persistida/exibida;** sem rejeitar ou remover alguém da fila pelo organizador.
- **Testes de concorrência por timing nas corridas livres** (`entrar x entrar`, convite x aprovar, convite x solicitar, repetidos em laço): as repetições não provam por si só que uma corrida seria detectada; quem prova a serialização são os testes determinísticos com conexão externa segurando o lock (convite x convite, convite x sair nas duas ordens, cancelar ocorrência x entrar/convidar).
- **E-mail do convidado não é revalidado no convite** (mesmo padrão da aprovação); `Waitlisted` de ocorrência encerrada fica órfã (como a P-B da 0011).
- **Copy** da espera (botão, banner, aba, mensagens) escrita pelo Dev e não conferida contra o `BRAND.md`.

## Testes da spec 0018 (notificações in-app)

Cobertura (detalhe em `TESTING.md`): back-end em `src/Tests/Fecha11.Api.Tests/Notifications/` (`NotificationsApiTests.cs`, `NotificationTriggersReservationsTests.cs`, `NotificationTriggersMatchesTests.cs`, `MatchReminderJobTests.cs`, mais `NotificationTestSupport.cs`), integração com Postgres real; front-end Vitest (sino, feed, `/notificacoes`, hooks de `web/lib/notifications.ts`) e E2E Playwright em `web/e2e/` (ver o plano `.plans/0018-in-app-notifications-plan.md` para os arquivos finais e as contagens).

- **Resultado da implementação:** código e testes concluídos; os números finais de testes, gates e E2E são registrados no plano `.plans/0018-in-app-notifications-plan.md` (back verificado com 850 testes verdes, 55 deles novos em `Notifications/`).
- **Comandos:** `dotnet test Fecha11.slnx` (em `/src`; `--filter "FullyQualifiedName~Notifications"` roda só os da 0018), `npm run test` (em `/web`) e, por arquivo, `npx playwright test <arquivo>` (em `/web`; E2E por arquivo por causa do flake de `confirmar-email`).
- **Banco de teste:** vazio e dedicado (nunca `fecha11_dev`). Se a 5432 estiver ocupada por container alheio, subir um Postgres+PostGIS temporário na **5440** e apontar a API (`ConnectionStrings__Fecha11Db`) e os testes (`FECHA11_TEST_DB_CONNECTION`) para ele. **A migration `AddNotifications` precisa estar aplicada nesse banco** (`dotnet ef database update --project Api` com a connection string do banco de teste; o CI já a aplica no banco do job); sem ela, qualquer gatilho falha com `500`/tabela inexistente. Depois de uma rodada de E2E, `TRUNCATE "AspNetUsers" CASCADE` só no banco de teste antes do próximo `dotnet test`; processo ou container alheio nunca é encerrado. A limpeza dos testes (`RegistrationTestCleanup`) apaga as `Notifications` dos usuários antes deles, por causa da FK `Restrict`.
- **Checklist manual:** com dois usuários, pedir vaga (o organizador vê a notificação com o link para `#pedidos`), aprovar (o solicitante vê no sino e, ao clicar, vai à partida e a notificação vira lida), cancelar a partida e conferir os destinatários; conferir o sino nos cabeçalhos de `/explorar`, `/perfil`, `/minhas-partidas`, `/matches/[id]` e `/partidas/criar` e a página `/notificacoes` (celular e teclado). O lembrete exige o servidor Hangfire ligado: conferir no log `SendMatchRemindersJob concluído` com uma partida a menos de 3 h.

**Dívidas e limites desta spec:**

- **O registro do recorrente `match-reminders` não é coberto por teste:** os testes usam `Hangfire:StartServer=false`, então o `AddOrUpdate` de `Program.cs` nunca roda na suíte; só a resolução do job pelo container e o `ExecuteAsync` (com `TimeProvider` fixo) são testados. Verificar à mão ao subir com o servidor ligado.
- **Lembrete depende do servidor Hangfire acordado:** hibernação do Render free (ADR 0005) pode atrasar ou impedir o lembrete (ver `INFRASTRUCTURE.md`).
- **Renderer:** o payload sempre leva a ocorrência representante; só o link omite `occurrenceId` na série. O ramo "(1 data)" do texto é inalcançável para `MatchCancelled` (no `MatchUpdated` a contagem não aparece no texto); a contagem de série só é gravada com 2+ datas (cancelamento e edição de série); a contagem é por operação, não por usuário.
- **Retenção A DEFINIR e sem expurgo:** a tabela `Notifications` cresce sem limite (`DATA.md`); sem preferências por tipo/canal.
- **Cabeçalho global (P-8): resolvido pela spec 0030.** O sino mora no `AppHeader`, uma instância por tela; só o detalhe da partida mantém o sino local sobre a capa.
- **Polling, não tempo real:** a contagem atualiza a cada 60 s e ao voltar o foco da aba; o E2E recarrega a página em vez de esperar o intervalo.
- **Lembrete extra** possível a quem cancelou entre a leitura e o `INSERT` (sem lock) e lembrete não revogado se a partida for cancelada depois de gerado.
- **Falha do `INSERT` da notificação reverte a operação de negócio** (P-5): coberto por teste de atomicidade, aceito como premissa.
- **Copy** das notificações e da UI escrita pelo Dev e não conferida contra o `BRAND.md`.

## Testes da spec 0019 (notificações por e-mail)

Cobertura (detalhe em `TESTING.md`): back-end em `src/Tests/Fecha11.Api.Tests/Notifications/` (`NotificationEmailOutboxFoundationTests.cs`, `SendNotificationEmailsJobTests.cs`) e E2E Playwright `web/e2e/notificacoes-email.spec.ts`.

- **Comandos:** `dotnet test Fecha11.slnx` (em `/src`; `--filter "FullyQualifiedName~Notifications"` roda os da 0018 e da 0019), `npm run test` (em `/web`) e `npx playwright test e2e/notificacoes-email.spec.ts` (em `/web`, por arquivo). Banco de teste vazio e dedicado, com **todas** as migrations aplicadas (inclui `AddNotificationEmailOutbox`); sender fake, sem Resend real.
- **Resultado da implementação:** números finais de testes, gates e E2E registrados no plano `.plans/0019-email-notifications-plan.md`.
- **Passo manual (responsável, depois de provisionar o Resend e verificar o domínio `fecha11.app`):** em ambiente com `RESEND_API_KEY` real, `FRONTEND_URL` https e a migration aplicada, pedir vaga numa partida com dois usuários reais e conferir que o organizador **recebe o e-mail na caixa de entrada** (remetente `notificacoes@fecha11.app`, assunto e tom corretos, link abre `/matches/{id}` após login, não cai em spam). Essa evidência (spec §10, "e-mail real recebido") **não é automatizável** e fica por conta do responsável; registrar no PR.

**Dívidas e limites desta spec:** sem opt-out/preferência (LGPD/UX); cota do Resend A DEFINIR; hibernação do Render atrasa e-mails e lembretes; retenção das colunas `Email*` A DEFINIR; o registro do recorrente `notification-emails` não é coberto (só que não é registrado com `StartServer=false`); `Sent` = aceito pelo Resend, sem webhook de bounce; copy dos e-mails não conferida contra o `BRAND.md`.

## Testes da spec 0020 (push no aparelho)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Notifications"`), `npm run lint`, `npm run test` e `npx playwright test e2e/push-notifications.spec.ts` (em `/web`; os E2E sobem back e front pelo `playwright.config.ts`, com o Postgres no ar).
- **Resultado da implementação:** números finais de testes, gates e E2E registrados no plano `.plans/0020-push-notifications-plan.md`.
- **Passo manual (responsável):** gerar um par VAPID de produção, configurar `VAPID_PUBLIC_KEY`/`VAPID_PRIVATE_KEY`/`VAPID_SUBJECT` no Render, e num navegador real ativar os avisos em `/notificacoes`, gerar um evento (ex.: pedido de vaga) e conferir o aviso, o clique abrindo a partida e a desativação.

**Dívidas e limites desta spec:** sem preferência por tipo de evento (liga/desliga único por aparelho); iOS exige o app na tela inicial (PWA); hibernação do Render atrasa os avisos; a rotina futura de anonimização deve apagar `PushSubscriptions`.

## Testes da spec 0021 (avaliação do organizador)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Reviews"`), `npm run lint`, `npm run test` e `npx playwright test e2e/match-reviews.spec.ts` (em `/web`; o E2E usa o endpoint de dev `move-to-past`, só em `Development`).
- **Resultado da implementação:** números finais de testes e gates registrados no plano `.plans/0021-match-organizer-reviews-plan.md`.
- **Passo manual (responsável):** aplicar a migration `AddReviews` no banco de produção antes do deploy do back-end (o `Program` não aplica migrations sozinho).

**Premissas ainda não confirmadas:** janela de edição de 7 dias contada do primeiro envio; sem idade máxima para avaliar; a média aparece já a partir da primeira avaliação (sem mínimo). **Limites:** sem perfil público do organizador, sem denúncia/moderação de comentário, sem resposta do organizador.

## Testes da spec 0022 (estatísticas de jogador)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~PlayerStatisticsTests"`), `npm run lint`, `npm run test` e `npx playwright test e2e/player-statistics.spec.ts` (em `/web`; o E2E usa o endpoint de dev `move-to-past`, só em `Development`).
- **Resultado da implementação:** números finais registrados no plano `.plans/0022-player-statistics-plan.md`. Sem migration.

**Premissas e limites:** sequência por série ignora data cancelada; cada encontro conta como um jogo; sem controle de presença (quem faltou conta); sem página de estatísticas de terceiros no front (só o endpoint); cálculo na leitura, sem cache (revisitar com volume).

## Testes da spec 0023 (emblemas)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~MyBadgesTests|FullyQualifiedName~BadgeNotificationTests"`), `npm run lint`, `npm run test` e `npx playwright test e2e/achievement-badges.spec.ts` (em `/web`; o E2E usa o endpoint de dev `move-to-past`, só em `Development`).
- **Resultado da implementação:** números finais registrados no plano `.plans/0023-achievement-badges-plan.md`. Migration `AddUserBadges` (aditiva).

**Premissas e limites:** concessão só ao abrir o perfil (quem não abre não recebe emblema nem notificação); emblema permanente; sem perfil público; sem contadores de progresso ("faltam N") — premissa ainda não confirmada.

## Testes da spec 0024 (grupos de amigos)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Fecha11.Api.Tests.Groups"`), `npm run lint`, `npm run test` e `npx playwright test e2e/friend-groups.spec.ts` (em `/web`).
- **Resultado da implementação:** números finais no plano `.plans/0024-friend-groups-manage-plan.md`. Migration `AddGroups` (aditiva).

**Premissas e limites:** convite sem expiração; sem transferência de criador; deduplicação permanente da notificação de convite.

## Testes da spec 0025 (grupos nas partidas)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~GroupMatchInviteTests|FullyQualifiedName~GroupMatchFilterTests"`), `npm run lint`, `npm run test` e `npx playwright test e2e/friend-groups-match.spec.ts` (em `/web`). Sem migration.
- **Resultado da implementação:** números finais no plano `.plans/0025-friend-groups-match-integration-plan.md`.

**Premissas e limites:** convite só para a próxima ocorrência; sem ordenação por turma (só filtro); membro que sai durante o convite ainda pode receber a reserva; notificação em massa sem opt-out.

## Testes da spec 0026 (chat da partida)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Fecha11.Api.Tests.Chat"`), `npm run lint`, `npm run test` e `npx playwright test e2e/match-chat.spec.ts` (em `/web`). Migration `AddChat` (aditiva).
- **Resultado da implementação:** números finais no plano `.plans/0026-match-group-chat-plan.md`.

## Testes da spec 0027 (mensagens diretas)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Fecha11.Api.Tests.Messages"`), `npm run lint`, `npm run test` e `npx playwright test e2e/direct-messages.spec.ts` (em `/web`). Migration `AddDirectMessages` (aditiva).
- **Resultado da implementação:** números finais no plano `.plans/0027-direct-messages-plan.md`.

## Testes da spec 0028 (pagamento manual)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~PaymentTrackingTests"`), `npm run lint`, `npm run test` e `npx playwright test e2e/match-payment-tracking.spec.ts` (em `/web`). Migration `AddReservationPaymentStatus` (aditiva).
- **Resultado da implementação:** números finais no plano `.plans/0028-match-payment-tracking-plan.md`.

**Premissas e limites:** só texto, 2000 caracteres; sem websocket (polling de ~10 s); sem denúncia, moderação nem purga; aviso agregado sem e-mail.

## Testes da spec 0015 (capa da partida)

Cobertura (detalhe em `TESTING.md`): back-end em `src/Tests/Fecha11.Api.Tests/Media/` e `Matches/` (`MatchImageUploadTests`, `MatchCoverImageResponseTests`), front em `web/tests/cover-image-picker.test.tsx` e E2E `web/e2e/match-cover.spec.ts`.

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Media|FullyQualifiedName~MatchImage"`), `npm run test` e `npx playwright test e2e/match-cover.spec.ts` (precisa do Postgres no ar; o storage é fake em `Development`).
- **Passo manual (Bruno, depois de provisionar):** (1) criar o bucket público no Supabase e definir `SUPABASE_URL`, `SUPABASE_STORAGE_KEY` e `SUPABASE_STORAGE_BUCKET` no Render; (2) em preview deploy do Vercel, enviar uma foto de ~5 MB (o limite de corpo do rewrite é o ponto não verificado — plano B: upload direto para a API com CORS); (3) a foto do Google Places foi retirada (ADR 0039): não há passo manual do Google para a capa.
- **Dívidas e limites desta spec:** sem barra de progresso do upload (`apiFetch` usa `fetch`); caminho de rejeição de WebP animado sem teste automatizado (difícil de gerar o arquivo); objetos órfãos no storage após falha ao apagar são aceitos (só logados).

## Testes da spec 0029 (assinatura do organizador)

- **Comandos:** `dotnet test Fecha11.slnx` (`--filter "FullyQualifiedName~Subscriptions"`), `npm run lint`, `npm run test` e `npx playwright test e2e/organizer-subscription.spec.ts` (em `/web`; a API do E2E sobe com `Billing__Provider=Fake` via `playwright.config.ts`). Migration `AddOrganizerSubscriptions` aplicada (`dotnet ef database update --project Api`).
- **Resultado da implementação:** números finais no plano `.plans/0029-organizer-subscription-plans-plan.md`.
- **Passo manual:** com `Billing__Provider=Fake` e `Billing__WebhookSecret` definidos em Development, abrir `/assinatura`, assinar pelo checkout simulado e conferir limite/destaque. Em produção a cobrança fica `None`: `/assinatura` mostra indisponível e o link do perfil não aparece.
- **Limites:** o adaptador real do Stripe foi entregue na spec 0039 (seção abaixo); o checkout real em sandbox ainda não foi executado e a funcionalidade não é ligada em produção.

## Testes da spec 0039 (adaptador Stripe da assinatura)

- **Comandos (sem rede, com `Billing:Provider=Fake` ou handler falso):** `dotnet test Fecha11.slnx --filter "FullyQualifiedName~Subscriptions"`, `dotnet format Fecha11.slnx --verify-no-changes`, em `/web` `npm run lint`, `npm run test`, `npm run build` e `npx playwright test organizer-subscription` (o filtro casa os dois arquivos de E2E da assinatura). Números finais no plano `.plans/0039-stripe-billing-adapter-plan.md`.
- **Não coberto por teste automatizado:** o timeout real de 10 s e o aviso de `api_version` divergente do evento; chave `sk_live_` aceita fora de `Development`.
- **Roteiro de evidência em sandbox (R9) — status: pendente: aguarda a conta Stripe de Bruno.** Ninguém executou ainda; nada abaixo está registrado como feito. A virada para produção (`Billing__Provider=Stripe` com chaves `live` no Render) é **decisão separada**, fora da spec 0039, e só depois deste roteiro.
- **Nota de 2026-12-20 (R9):** achado no sandbox: a versão `2026-12-16.endive` removeu `payment_method_types` do Checkout (HTTP 400); o adaptador passou a enviar `allowed_payment_method_types[0]=card`. Os testes com handler falso não pegaram porque não validam o contrato real do Stripe; por isso a evidência em sandbox (R9) é obrigatória; outras mudanças da versão (billing cycle anchor unificado em `2026-09-30.endive`) ainda precisam ser conferidas no sandbox.
  1. **Conta e preço:** criar a conta Stripe (Brasil) em modo de teste, um produto e um preço recorrente mensal de **R$ 19,90 (BRL)**; anotar o `price_…` (vai em `Billing__StripePriceId`).
  2. **Chave restrita de teste:** criar uma chave `rk_test_…` com as permissões mínimas (escrita em _Checkout Sessions_ e em _Subscriptions_, que inclui leitura). Se alguma chamada voltar `403`, ajustar a permissão que o Stripe apontar. Guardar em `STRIPE_SECRET_KEY` (user-secrets ou variável de ambiente local; nunca no repositório).
  3. **Endpoint do webhook:** em _Developers → Webhooks_, criar o endpoint com a **mesma versão de API** da constante `StripeBillingGateway.StripeApiVersion` (`2026-12-16.endive`) e os quatro eventos `checkout.session.completed`, `customer.subscription.updated`, `customer.subscription.deleted` e `invoice.payment_failed`. Para o teste local o segredo `whsec_…` é o que o `stripe listen` imprime (passo 5), não o do painel.
  4. **Revenue recovery:** em _Billing → Revenue recovery_, configurar para **cancelar a assinatura quando as tentativas de cobrança acabarem**. Sem isso, `unpaid` encerra sem aviso e `past_due` nunca expira.
  5. **Subir local:** `Billing__Provider=Stripe`, `Billing__StripePriceId`, `Billing__WebhookSecret` e `STRIPE_SECRET_KEY` definidos (`Billing__PlanPriceLabel` é opcional: sem ela a tela só omite o preço); `FRONTEND_URL` apontando para o front local. Em outro terminal: `stripe listen --forward-to http://localhost:5047/api/v1/billing/webhook` (usar a versão de API do endpoint, se a CLI permitir) e copiar o `whsec_…` impresso para `Billing__WebhookSecret`. Conferir que a API sobe; sem uma das três obrigatórias (ou com chave `live` em `Development`) ela deve recusar a subida.
  6. **Assinar com sucesso:** logar como organizador verificado, abrir `/assinatura`, **Assinar**, pagar com o cartão `4242 4242 4242 4242` (validade futura, CVC qualquer). Esperado: volta a `/assinatura?checkout=sucesso`, "Confirmando seu pagamento" e em seguida assinatura ativa; limite de partidas liberado e destaque na busca.
  7. **Falha de pagamento:** repetir com o cartão `4000 0000 0000 0341` (aceita ao assinar e recusa na cobrança seguinte) e disparar a falha com `stripe trigger invoice.payment_failed` (ou avançar a cobrança no painel). Esperado: `PastDue`; ao esgotar as tentativas e a assinatura ser cancelada por falha de pagamento, `Ended` e aviso `SubscriptionPaymentFailed`. **Pergunta aberta (plano):** o Test Clock só vale para cliente criado com `test_clock` e o checkout não envia `customer`; se não servir, registrar como a renovação/falha foi simulada.
  8. **Cancelar pela tela:** em `/assinatura`, **Cancelar**; esperado "ativa até o fim do período" (`cancelAtPeriodEnd`), benefício mantido; conferir `cancel_at_period_end=true` no painel.
  9. **Idempotência:** reenviar um evento já entregue (`stripe events resend evt_…` ou _Resend_ no painel); esperado `200` sem mudar o estado nem duplicar o aviso.
  10. **Segredos fora do log:** com a API rodando durante todo o roteiro, buscar na saída do console e nos logs por `sk_`, `rk_`, `whsec_` e `sub_` (e também `cus_`/`cs_`): **nenhuma ocorrência**.
- **Anexar como evidência (no `QA.md`, com data e quem executou):** prints/descrição de cada etapa (assinar, ativa, falha, cancelar, reenvio), a resposta de `GET /api/v1/me/subscription` em cada estado, os eventos entregues no painel do Stripe (tipo e status HTTP; **sem** ids nem segredos), a versão de API do endpoint, e a confirmação da busca por `sk_`/`rk_`/`whsec_`/`sub_` sem resultados. Mascarar qualquer id antes de colar.
- **Dívidas e limites:** sem portal do cliente, cartão recusado só se resolve cancelando e assinando de novo; assinatura em dobro (dois checkouts abertos antes do webhook) é risco conhecido; o job de reconciliação com o Stripe fora do ar pode levar até ~33 min por execução.

## Testes da spec 0030 (navegação global e home)

- **Arquivos:** Vitest `web/tests/app-nav.test.tsx` (itens por sessão anônimo/logado/`loading`, esqueleto sem itens de nenhum estado, item ativo e `aria-current`, `nav` com `aria-label`, `/login` sem barra inferior, variação do detalhe da partida, Assinatura só com a cobrança ligada, Sair da barra superior), `web/tests/page.test.tsx` (home anônima e logada), `web/tests/logout-redirect.test.ts` (`logoutAndGoHome`: `logout()` e depois navegação completa para `/`) e um teste de Sair em `perfil.test.tsx` (`explorar-location`, `minhas-partidas`, `minhas-partidas-entradas` e `match-details-notification-bell` foram revisados e não precisaram de mudança); Playwright `web/e2e/global-navigation.spec.ts` (390×844 e 1280×800: barra inferior x superior, `/login` sem barra, um sino por tela, detalhe da partida sem sobreposição, home por sessão, Sair terminando em `/`, temas e teclado).
- **Comandos (em `/web`):** `npm run lint`, `npm run build`, `npm run test` e `npx playwright test e2e/global-navigation.spec.ts` (porta via `E2E_WEB_PORT` se a 3000 estiver ocupada).
- **Resultado (2026-12-13):** Vitest 66 arquivos / 940 testes verdes; Playwright `global-navigation` 27/27 em uma rodada; `notifications` e `notificacoes-email` 7/7; build e lint ok. Números e desvios por fatia em `.plans/0030-global-navigation-home-plan.md`.
- **Passo manual:** checklist manual em 390×844 e 1280×800 (barra inferior sem cobrir conteúdo, barra de reserva do detalhe acima da barra global, teclado, temas claro e escuro).

**Dívidas e limites desta spec:**

- **Falha de `confirmar-email` em 2026-12-13:** `register.spec.ts`, `login.spec.ts:76` e `password-recovery.spec.ts:83` falharam nesse dia, inclusive na `main` limpa (verificado com `git stash` rodando `register.spec.ts`). Por isso o trecho de logout de `login.spec.ts` e de `password-recovery.spec.ts` (agora esperando `/` em vez de `/login`) não pôde ser verificado ponta a ponta nesses specs; o logout para `/` é provado por `global-navigation.spec.ts`. Soma-se à flake `confirmar-email` já registrada acima.
- **Falha intermitente única em `notifications.spec.ts:309`** ("aprovação: solicitante vê ... no sino e em /notificacoes"): em uma rodada a recarga de `/notificacoes` caiu em `/login` (sessão não restaurada); em 5 rodadas seguintes do mesmo arquivo passou (5/5 em todas). Causa não confirmada, e não foi comparada com a `main`; `session.ts` e `auth-context.tsx` não foram alterados. Reavaliar se reaparecer.
- **Limite de login em dev:** `AuthEndpoints` = 100/min por IP; rodar `global-navigation` com `--repeat-each` estoura o limite e gera falhas de sessão que não são do produto.
- **"Assinatura só com cobrança ligada" não é coberta no E2E:** a API de desenvolvimento do E2E desta spec roda com `Billing__Provider=None`; a regra é coberta só no Vitest.
- **Anônimo com Explorar** desde a spec 0031 (`/explorar` deixou de ser rota protegida; ver "Testes da spec 0031").
- **Ordem das barras no detalhe da partida** (reserva logo acima da global) a confirmar visualmente por Bruno.
- **Contraste e temas** conferidos por tokens e pelo E2E, não por teste visual.

## Testes da spec 0031 (explorar sem conta)

- **Back-end (xUnit, Postgres real):** `src/Tests/Fecha11.Api.Tests/Matches/MatchListingAnonymousTests.cs` e `SearchLocationAnonymousTests.cs` (22 testes): `200` sem token com o conjunto exato de 16 chaves no JSON bruto (sem `latitude`, `longitude`, `organizerId`, `address`, `description`); `fromMyGroups=true` ignorado; logado idêntico a hoje, com coordenadas; token expirado e malformado/não-Bearer = `401`; `403 email-not-verified` no caminho manual; `Cache-Control: no-store` e `Vary: Authorization`; `distanceKm` sem coordenadas com localização; `429` por IP (factory dedicada com `RateLimiting:PublicMatchList:PermitLimit` = 2, no padrão `PreviewLimitFactory`), IP distinto via `X-Forwarded-For` com cota própria, token inválido contando na cota anônima, logado sem `429` desta policy; `search-location` anônimo: `200` com coordenadas, `400` com endereço curto, `401` com token expirado e `429`.
- **Front-end (Vitest):** `explorar.test.tsx` (anônimo vê a lista e chama a API sem token), `explorar-map.test.tsx`, `app-nav.test.tsx`, `nav-items-explorar.test.ts`, `proxy-protected-routes.test.ts`, `match-pins.test.ts`.
- **E2E (Playwright):** `web/e2e/public-explore.spec.ts` (lista anônima, filtros, convite no lugar do mapa, clique leva ao login e volta ao detalhe, resposta de rede sem `latitude`/`longitude`; o `429` usa stub via `page.route`) e specs antigos ajustados: `match-listing`, `interactive-map`, `global-navigation`.
- **Dívidas e limites reais (rodada de 2026-12-13):**
  - **Ambiente do E2E:** a API nova só foi exercitada porque o `playwright.config.ts` passou a aceitar `E2E_API_PORT` (padrão 5047). O ambiente local tinha a API antiga na 5047 e o `next dev` na 3000; a rodada usou uma cópia do front na 3001 (`E2E_WEB_PORT`) e a API nova na 5048.
  - **Falhas em `confirmar-email`** ("O link de verificação é inválido ou expirou"): `register`, `login.spec.ts:76` e `password-recovery.spec.ts:83` (também na `main` limpa) e, nesta rodada, `match-post-auth-redirect.spec.ts:171` e `profile-preferences.spec.ts:96`, mesmo com `--workers=1`. Mesma assinatura; **não foi verificado isoladamente na `main`** se os dois últimos já falhavam antes.
  - **`global-navigation`:** uma rodada teve 5 falhas logo depois da de `public-explore` e passou 27/27 na seguinte. Causa não provada; suspeita: limite de login (100/min por IP) do ambiente de dev.
  - **Depois da revisão do Advisor** (`markAnonymous`, `Vary` por `Append`, `429` em "carregar mais"): `public-explore` 8/8, `match-listing` 2/2, `interactive-map` 4/4 e `global-navigation` 26/27; o teste que falhou (`:570`, Sair em `/partidas/criar`, `nav-top-logout` não visível) passou 4/4 na repetição (intermitente, causa não provada).
  - **Cabeçalho `Authorization:` vazio:** o controller usa `ContainsKey` (presente = não anônimo), mas o TestServer entrega o cabeçalho vazio como ausente; provar o `401` exigiria um teste com Kestrel real (pendência).
  - **`429` real só no xUnit:** no E2E é um stub via `page.route`.
  - **xUnit rodou em `Release`** num banco dedicado (`fecha11_test0031`): o `Debug` estava bloqueado pelo `Fecha11.Api.exe` do desenvolvedor em execução.
  - **Não coberto por teste automatizado:** o `X-Forwarded-For` forjado direto no Render (depende da topologia, ver `SECURITY.md`) e o aspecto visual do convite do mapa.
- **Verificação manual (conferida por Bruno em 2026-12-18):** janela anônima em `/explorar`, em 390×844 e 1280×800: lista, filtros, GPS, endereço digitado, convite no lugar do mapa, clique numa partida leva ao login e volta ao detalhe, `Entrar`/`Criar conta`/`Explorar` na navegação.

## Testes da spec 0037 (menu do perfil com uma tela por seção)

- **Arquivos:** só front-end. Vitest: `web/tests/profile-menu.test.tsx` (menu agrupado, testids, Assinatura condicional), `perfil-dados.test.tsx`, `perfil-preferencias.test.tsx`, `perfil-foto.test.tsx` (subtelas: `h1`, Voltar antes do `h1`, redirecionamento de anônimo, "Carregando…", erro de leitura), `perfil.test.tsx`, `app-nav.test.tsx` e `proxy-protected-routes.test.ts` (+ rotas). Playwright: `web/e2e/profile-menu.spec.ts` (novo) e os ajustes em `profile-preferences`, `profile-photo` e `global-navigation`.
- **Comandos (em `/web`):** `npm run lint`, `npx tsc --noEmit`, `npm run build`, `npm run test` (Vitest completo) e o Playwright **arquivo a arquivo**: `npx playwright test e2e/profile-menu.spec.ts`, depois `profile-photo`, `profile-preferences`, `password-recovery` e `global-navigation`, cada um num comando próprio. Rodar o lote inteiro num só processo da API estoura o limite de taxa de sessão em Development (`429`) e gera falhas que passam isoladas.
- **Resultado (2026-12-18):** Vitest 92 arquivos / 1292 testes verdes; lint, `tsc` e build ok; Playwright isolados verdes: `profile-menu` 9 testes (8 em celular e 1 em desktop), `profile-photo` 4/4, `profile-preferences` 7/7, `global-navigation` 27/27, `reservation-request` 6/6. Evidência por fatia em `.plans/0037-profile-menu-sections-plan.md`.
- **Dívidas e limites desta spec:**
  - **Falha pré-existente, não relacionada:** `push-notifications.spec.ts:263` falha também fora desta mudança.
  - **Lote único estoura o limite de taxa:** as falhas de rodar vários arquivos juntos só ocorrem no mesmo processo da API (limite de sessão em Development, `429`); isoladas passam.
  - **Capturas** 390×844 e 1280×800 conferidas à mão (script avulso fora do repositório): nome longo ocupa duas linhas, com reticências ao fim ("ORGANIZADOR DE…") por causa da fonte de exibição; **aceito por Bruno em 2026-12-18** (truncado com reticências).
  - **Decidido por Bruno em 2026-12-18:** Estatísticas, Medalhas e Avaliações recebidas permanecem em `/perfil`, abaixo do menu; o link "Completar perfil" do detalhe da partida aponta para `/perfil/dados`.

## Template de evidência

```markdown
## Evidência — <gate ou verificação>

- Comando: `<comando real>`
- Resultado: <saída real, resumida>
- Data: aaaa-mm-dd
```

## Template de bug

```markdown
## Bug — <título curto>

- **Onde:** <tela/endpoint/fluxo>
- **Passos para reproduzir:** 1. ... 2. ...
- **Esperado:** ...
- **Observado:** ...
- **Severidade:** crítica | alta | média | baixa
- **Evidência:** <log, screenshot, comando>
```

## Decisões e premissas

| Item                                                                                                                                                        | Estado                                                                                 | Origem                                                       | Impacto                                                       | Dono (se pendente) |
| ----------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- | ------------------------------------------------------------ | ------------------------------------------------------------- | ------------------ |
| Tipos de gate aceitos (lint, build, testes, arquitetura, E2E)                                                                                               | sugestão aprovada                                                                      | Rodadas de qualidade/operação e arquitetura, 2026-12-04      | Define os gates-alvo acima                                    | —                  |
| E2E sempre Playwright                                                                                                                                       | decidido (regra fixa do fluxo)                                                         | R7 rodada C, 2026-12-04                                      | Gate 8                                                        | —                  |
| Comandos exatos de cada gate                                                                                                                                | decidido                                                                               | Spec de fundação, Fatia 4 (CI), 2026-12-05                   | Gates 1–6 executáveis e rodando em `.github/workflows/ci.yml` | —                  |
| Como subir o ambiente local                                                                                                                                 | decidido                                                                               | Spec de fundação, Fatia 4, 2026-12-05                        | Passo a passo real documentado acima                          | —                  |
| Edição/cancelamento por ocorrência e série: provas de concorrência por lock externo e `Task.WhenAll`, Postgres temporário na 5440, E2E por arquivo          | decidido e implementado                                                                | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 | Seção "Testes da spec 0014" acima; dívidas listadas nela      | —                  |
| Notificações in-app: Postgres temporário na 5440 com a migration `AddNotifications` aplicada, E2E por arquivo, registro do recorrente não coberto por teste | decidido e implementado (código e testes concluídos; em implementação até o commit/PR) | Spec `0018-in-app-notifications`, 2026-12-11                 | Seção "Testes da spec 0018" acima; dívidas listadas nela      | —                  |

## Testes da spec 0016 (mapa interativo)

Back-end (xUnit, Postgres real): `Matches/MatchMapCoordinatesTests.cs` — coordenada aproximada (2 casas, `AwayFromZero`, valor armazenado ausente do JSON), ordenação pela distância real, `distanceKm` com 1 casa, mesma coordenada para ocorrências da mesma partida, detalhes/preview sem coordenadas.

Front-end: Vitest `web/tests/{match-pins,maps-config,match-map,explorar-map}.test.ts(x)` (agrupamento de pins, configuração, `MatchMap` com `FakeMapView`, toggle e `?view=mapa`, cap de 200, erro parcial, lista sem busca na visão Mapa, redirect de anônimo, **substituído na spec 0031**: o anônimo vê a lista e o convite no lugar do mapa) e `proxy-protected-routes.test.ts` (desde a spec 0031 `/explorar` não é mais protegida, então o proxy já não trata `?view=mapa`). E2E Playwright `web/e2e/interactive-map.spec.ts` (back e banco reais, **mapa falso** via `NEXT_PUBLIC_MAPS_FAKE=1`): pin agrupado → mini-card → detalhes; filtro aplicado no Mapa persiste na Lista; vazio; anônimo volta ao Mapa depois do login (desde a spec 0031, a partir do convite do mapa em `/explorar`, que o anônimo agora abre).

**Não coberto por teste automatizado:** `components/maplibre-map-view.tsx` (MapLibre + supercluster; jsdom e o headless do CI não garantem WebGL). Verificação manual (executada por Bruno em 2026-12-18, com tiles reais):

1. Em dev, com `NEXT_PUBLIC_MAP_STYLE_URL` apontando para um style OpenStreetMap, abrir `/explorar` → **Mapa** num navegador com WebGL.
2. Pins na posição aproximada; afastar o zoom forma clusters; clicar num cluster aproxima; clicar num pin abre o mini-card (foco nele; `Esc` fecha e devolve o foco ao pin).
3. Alternar Lista ↔ Mapa algumas vezes: o mapa reaparece com o tamanho certo (P-8) e os filtros continuam aplicados.
4. Tema escuro: com `NEXT_PUBLIC_MAP_STYLE_URL_DARK` o estilo troca; sem ela, permanece o claro.
5. Conferir a atribuição "© OpenStreetMap contributors" visível.
6. **B4 (conferido por Bruno em 2026-12-18):** termos de uso, limites e style escuro do OpenFreeMap.

**Smoke do MapLibre real (executado em 2026-12-12, não versionado):** Chromium headless com WebGL por swiftshader, `NEXT_PUBLIC_MAP_STYLE_URL` apontando para um style local interceptado (fundo + uma fonte GeoJSON), sem rede de tiles. Em `next dev` **e** em build de produção: o canvas monta com tamanho correto, o polígono GeoJSON é desenhado (prova que o worker processa dados), o pin agrupado aparece com a contagem certa, abrir/fechar o mini-card (`Esc`) funciona e o ciclo Lista → Mapa mantém o canvas dimensionado; atribuição "© OpenStreetMap contributors" visível. Esse smoke achou o defeito "Worker failed to load" (o MapLibre deduz a URL do worker de `import.meta.url` do bundle do Next, que não contém o worker): corrigido servindo o worker como estático (`web/scripts/copy-maplibre-worker.mjs`, rodado em `predev`/`prebuild`, e `setWorkerUrl` em `maplibre-map-view.tsx`). Não foi versionado como teste da suíte por depender de WebGL no runner; o checklist manual abaixo continua obrigatório para o provedor de tiles real.

**Limites conhecidos:** o ambiente deste desenvolvimento rodou Postgres 16 / PostGIS 3.4 (CI usa 17 / 3.5); o E2E do mapa foi executado numa porta alternativa (`E2E_WEB_PORT=3100`) com Chromium pré-instalado do sandbox. Um `next dev` reaproveitado sem `NEXT_PUBLIC_MAPS_FAKE=1` quebra esse E2E (ver `web/e2e/README.md`).
