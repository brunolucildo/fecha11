# QA — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (gates-alvo); o CI real (`.github/workflows/ci.yml`) é a fonte de verdade de execução.
> **Status:** parcialmente implementado — gates 1–6 executáveis e rodando em CI (`.github/workflows/ci.yml`, Fatia 4); gates 7 e 8 ainda não
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Estado atual do baseline

Ainda não há baseline medido de qualidade (cobertura, dívida técnica). `QUALITY.md` só será criado quando houver a primeira medição real (ver `docs-catalog`, regra do catálogo).

## Pré-requisitos

- **Front-end (`/web`):** Node.js (versão em `.nvmrc`, raiz do repositório) + npm. Instalar dependências: `cd web && npm install`.
- **Back-end (`/src`):** .NET SDK 10.0.404 (fixado em `global.json`, raiz do repositório) — `dotnet restore` roda implicitamente em `dotnet build`/`dotnet test`.
- **Banco:** Docker (Docker Desktop no Windows/Mac) para subir o Postgres+PostGIS local via `docker-compose.yml` (raiz do repositório).

## Gates obrigatórios (ordem em que rodam)

Tipos de gate aceitos pelo responsável (rodada de qualidade/operação e de arquitetura, 2026-12-04). Gates 1–6 rodam em todo PR via `.github/workflows/ci.yml` (dois jobs: `front` e `back`); gates 7 e 8 ainda não entram no CI (ver nota abaixo de cada um).

| # | Gate | O que prova | Comando | Status |
|---|---|---|---|---|
| 1 | Lint (front) | Código JS/TS segue as regras ESLint/Prettier | `npm run lint` (em `/web`) | Rodando em CI |
| 2 | Analisadores (back) | Código C# segue os analisadores padrão do .NET | `dotnet format Fecha11.slnx --verify-no-changes` (em `/src`) | Rodando em CI |
| 3 | Build (front) | Front-end compila sem erro | `npm run build` (em `/web`) | Rodando em CI |
| 4 | Build (back) | Back-end compila sem erro | `dotnet build Fecha11.slnx` (em `/src`) | Rodando em CI |
| 5 | Testes unitários/integração (back) | Regras de negócio críticas (reservas, capacidade, waitlist, aprovação) estão corretas | `dotnet test Fecha11.slnx` (em `/src`; precisa do Postgres — service container em CI, `docker compose up -d` localmente) | Rodando em CI |
| 6 | Testes unitários (front) | Componentes e lógica de UI estão corretos | `npm run test` (em `/web`; Vitest — não inclui `web/e2e/**`) | Rodando em CI |
| 7 | Verificação de arquitetura | Nenhum módulo acessa `DbContext`/entidade interna de outro módulo (regra de `ARCHITECTURE.md`) | ⚠ A DEFINIR: comando do NetArchTest — ainda não implementado, por isso não entra em `.github/workflows/ci.yml` (deixado de fora de propósito, não é lacuna escondida) | Alvo |
| 8 | E2E (Playwright) | Jornadas críticas (cadastro → login → descoberta → reserva → aprovação) funcionam de ponta a ponta | `npx playwright test` (em `/web`, `playwright.config.ts` sobe front+back via `webServer`) — existe e roda localmente desde a Fatia 3, mas não faz parte do workflow de CI de PR | Existe, fora do CI de PR |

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
- 4 avisos `NU1902`/`NU1903` no restore do back-end (`System.Security.Cryptography.Pkcs` 9.0.0, vulnerabilidade conhecida em dependência transitiva) — não bloqueante, registrado desde a Fatia 2.
- `dotnet format Fecha11.slnx --verify-no-changes` aponta 5 erros `WHITESPACE` em `src/Api/Program.cs:172-176`, **pré-existentes na `main`** (confirmado em worktree limpo, ambiente local); não introduzidos pela spec 0009.
- Flake do E2E `confirmar-email` ("link inválido") sob execução repetida/paralela da suíte completa, em specs que passam pelo fluxo de confirmação (match-creation, match-discovery-filters, match-listing, register); todos passam isolados. Em dev (`next dev`, StrictMode) o `useEffect` de `confirmar-email` dispara `POST confirm-email` duas vezes (a 1ª abortada pelo cleanup, confirmado por contagem de requisições em 5 rodadas; a 2ª deu 200 em todas). A corrida em que a 2ª chamada recebe "inválido" depois de a 1ª já ter consumido o token é a explicação provável, mas **não foi reproduzida** nessas rodadas. Ocorre também em specs sequenciais (`--workers=1`), inclusive no E2E `match-post-auth-redirect` (spec 0009); só em dev, não em produção. Pré-existente da spec 0002, reproduzido na `main` limpa. Sugestão: guarda por `useRef` no efeito.
- 2 testes de `MatchListingTests` falham no banco `fecha11_dev` quando há muitas partidas futuras residuais de execuções antigas; passam em banco vazio. Pré-existente, não é regressão da 0009.
- Aviso intermitente de dev do Next: `Invariant: Route "/matches/[id]" did not produce a static shell` — ruído conhecido (`npm run build` e `next start` passam; origem em `dynamic-rendering-validation.js` do próprio Next). Revisitar se aparecer no build. **Spec 0010:** o aviso também apareceu nas rodadas de E2E da spec 0010 (`reservation-request`, `match-details`); **não foi verificado** se é pré-existente nesse cenário além do registro da 0009 acima.
- Flake `confirmar-email` (acima) voltou a derrubar 3 testes por rodada na suíte E2E **completa** da spec 0010, em specs diferentes a cada rodada; os specs `reservation-request` + `match-details` passam (12/12) rodados isoladamente. A suíte E2E completa, portanto, não ficou verde nessa spec por causa dessa flake pré-existente.

## Testes da spec 0010 (reserva, capacidade, vagas reais)

Back-end (xUnit, Postgres real; rodar em banco vazio, ver dívida de `MatchListingTests` acima):

| Arquivo (`src/Tests/Fecha11.Api.Tests`) | O que prova |
|---|---|
| `Matches/MatchReservationPersistenceTests.cs` | criar partida cria 1 reserva `Confirmed` e `ConfirmedCount = 1`; `CHECK` rejeita contador fora da faixa; índice único parcial (duplicata ativa recusada, nova reserva permitida após `Cancelled`); backfill idempotente (SQL executado 2x); contador = contagem real (R14) |
| `Reservations/ReservationAgeRulesTests.cs` | regra de idade (aniversário, fuso America/Sao_Paulo, data da ocorrência, sem data de nascimento) |
| `Matches/RequestReservationTests.cs` | `POST .../reservations`: automático com vaga, manual pendente sem consumir vaga, lotada, fora da faixa, `birth-date-required`, duplicada, cancelada/encerrada, ids trocados (`404`), `401`/`403` |
| `Matches/RequestReservationConcurrencyTests.cs` | concorrência real: 2 usuários na última vaga (50 repetições, exatamente 1 `Confirmed`), 20 usuários para 5 vagas, mesmo usuário 5x (1 linha, resto `already-reserved`, nunca `occurrence-full`, nenhum 500), cancelamento e mudança de `ApprovalMode` enquanto a solicitação espera a trava |
| `Matches/MatchReservedSlotsTests.cs` | `availableSlots` real (confirmadas e pendentes mistas), filtro/ordenação por disponibilidade, `address` só para `Confirmed`/organizador (JSON bruto sem rua/CEP para os demais; coordenadas nunca), `myReservationStatus`, `PATCH` com `capacity-below-confirmed`/`match-frozen` |

Front-end: Vitest `web/tests/match-details.test.tsx` (estados do botão, mensagem por erro, faixa confirmada/pendente, endereço só com confirmada, retry sem duplicar); Playwright `web/e2e/reservation-request.spec.ts` (automático, manual, lotada, fora da faixa, dois usuários em contextos separados disputando a última vaga: um `201` e um `409`, contador = linhas no banco) e `web/e2e/match-details.spec.ts` (ajustado: o organizador agora vê o próprio endereço).

Comandos: `dotnet test Fecha11.slnx` (em `/src`), `npm run test` e `npx playwright test reservation-request match-details` (em `/web`). Limite conhecido: a rodada negativa local ("sem a trava a corrida aparece") foi planejada e **não foi executada**; a serialização é provada pelo teste determinístico em que uma conexão externa segura a trava, não pela detecção probabilística de corrida nas repetições.

**Manual (checklist da spec):** duas abas com usuários diferentes disputando a última vaga de uma partida automática.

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

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Tipos de gate aceitos (lint, build, testes, arquitetura, E2E) | sugestão aprovada | Rodadas de qualidade/operação e arquitetura, 2026-12-04 | Define os gates-alvo acima | — |
| E2E sempre Playwright | decidido (regra fixa do fluxo) | R7 rodada C, 2026-12-04 | Gate 8 | — |
| Comandos exatos de cada gate | decidido | Spec de fundação, Fatia 4 (CI), 2026-12-05 | Gates 1–6 executáveis e rodando em `.github/workflows/ci.yml` | — |
| Como subir o ambiente local | decidido | Spec de fundação, Fatia 4, 2026-12-05 | Passo a passo real documentado acima | — |
