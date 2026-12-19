# AGENTS.md — Fecha11

> **Público:** qualquer agente de código ou pessoa que vá trabalhar neste repositório.
> **Fonte de verdade:** este arquivo é o índice; o conteúdo detalhado vive nos demais arquivos de `.docs/`.
> **Status:** implementado — specs `0001`–`0035` e `0038` mescladas na `main` (`0036` implementada na branch `feat/0036-layout-polish-390`; `0037` implementada na branch `feat/0037-profile-menu-implementation`, aguardando PR); spec `0039` (adaptador Stripe) implementada na branch `feat/0039-stripe-billing-adapter`; o que falta está em `ROADMAP.md` e nas pendências do `README.md` raiz (evidência do Stripe em sandbox, gate de arquitetura, A DEFINIR dos docs)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-06 (sincronização de status após a implementação da spec 0001) · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## O que é o projeto

Fecha11 é uma plataforma que conecta pessoas que querem jogar futebol amador com partidas próximas que têm vaga. Qualquer usuário com e-mail verificado pode organizar ou participar de partidas (futsal, society, campo), com aprovação manual ou automática de reservas e controle transacional de capacidade.

**Estado atual:** a fundação do projeto (spec `0001-project-foundation`) está implementada — `/web` (front-end) e `/src` (back-end) existem de verdade, com CI e hooks de pre-commit rodando. As specs `0001`–`0035` e `0038` estão implementadas e mescladas na `main`; a `0036` está implementada na branch `feat/0036-layout-polish-390` e a `0037` na branch `feat/0037-profile-menu-implementation` (aguardando PR); o adaptador real de pagamento (Stripe, spec `0039`, ADR 0040 `proposto`) está implementado no código, mas **sem evidência em sandbox** (roteiro pendente em `QA.md`, aguarda a conta Stripe de Bruno) e **desligado em produção** até Bruno decidir ligá-lo; sem isso a assinatura do organizador fica desligada (`Billing:Provider=None`).

## Leia antes de trabalhar

| Se você vai...                                                                                | Leia                                                                                     |
| --------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------- |
| Entender o produto, o público e as regras de negócio                                          | `BUSINESS.md`                                                                            |
| Entender a arquitetura, a stack e a estrutura de módulos                                      | `ARCHITECTURE.md`                                                                        |
| Escrever código (convenções, camadas, definição de pronto)                                    | `DEVELOPMENT.md`                                                                         |
| Rodar gates, validar uma mudança                                                              | `QA.md`                                                                                  |
| Escrever ou entender um teste                                                                 | `TESTING.md`                                                                             |
| Mexer em logs/métricas, ou decidir o que não logar                                            | `OBSERVABILITY.md`                                                                       |
| Mexer em deploy, ambientes, variáveis de ambiente                                             | `INFRASTRUCTURE.md`                                                                      |
| Modelar dados, entender entidades e retenção                                                  | `DATA.md`                                                                                |
| Desenhar ou consumir um endpoint                                                              | `API.md`                                                                                 |
| Lidar com autenticação, PII, LGPD                                                             | `SECURITY.md`                                                                            |
| Integrar Google Maps (back-end), mapa no navegador (MapLibre), Resend ou Supabase Storage     | `INTEGRATIONS.md`                                                                        |
| Fazer UI, saber cores/tipografia/componentes                                                  | `DESIGN.md`, `DESIGN_SYSTEM.md`                                                          |
| Implementar uma tela e ver o design aprovado                                                  | `assets/screens/README.md` (telas), `assets/tokens.css` (valores), `assets/logo/` (logo) |
| Escrever copy, entender tom de voz e identidade                                               | `BRAND.md`                                                                               |
| Saber o que é P0/P1/P2                                                                        | `ROADMAP.md`                                                                             |
| Saber como o processo de desenvolvimento funciona (Git, specs, planos, ADRs, execução por IA) | `RULES.md`                                                                               |

## Comandos reais

**Front-end (`/web`, Next.js):**

- Instalar: `npm install`
- Rodar em dev: `npm run dev` (`http://localhost:3000`)
- Build de produção: `npm run build`
- Lint: `npm run lint`
- Testes unitários (Vitest): `npm run test`
- Testes E2E (Playwright): `npm run test:e2e`

**Back-end (`/src`, ASP.NET Core):**

- Restaurar: `dotnet restore Fecha11.slnx`
- Build: `dotnet build Fecha11.slnx`
- Rodar: `dotnet run --project Api` (`http://localhost:5047`)
- Testes (xUnit, inclui integração com Postgres): `dotnet test Fecha11.slnx`
- Analisadores/formatação: `dotnet format Fecha11.slnx --verify-no-changes`
- Aplicar migrations: `dotnet ef database update --project Api`

**Banco local:** `docker compose up -d` (raiz do repositório) — Postgres+PostGIS via `docker-compose.yml`.

Detalhe completo (pré-requisitos, passo a passo de ambiente, gates de CI) em `QA.md`.

## Regras não negociáveis

1. **O plano manda.** Nenhum código é escrito sem um plano em `.plans/` com status `pronto para implementar`.
2. **Pendência bloqueante para todo o desenvolvimento.** Ao encontrar uma, pare tudo, pergunte e só retome com resposta explícita (lista completa em `RULES.md`, seção 8).
3. **Sem atribuição de IA em commits e PRs.** Nunca "Feito pelo Claude", "Generated with...", "Co-Authored-By" de IA.
4. **Testes E2E sempre com Playwright.** Sem exceção registrada neste projeto.

**Execução assistida por IA (resumo; detalhe em `RULES.md`, seção 10):** papéis por modelo habilitados — Advisor: Opus (valida plano e revisa, não edita código), Dev: Sonnet (implementa e corrige), Tester: Haiku (escreve/roda testes e gates, não altera código de produção). Iteração contínua: **desabilitada** — o agente para ao fim de cada fatia e pergunta antes de seguir.

## Fluxo Spec Driven e skills instaladas

```
pedido grande ──► breakdown-specs ──► N specs
pedido pequeno ─► create-spec ───────► 1 spec
ideia vaga ─────► feature-concept ───► spec + plano
spec vaga ──────► refine-spec
spec pronta ────► plano em .plans/ (obrigatório) ─► implement-me <slug> segue as fatias do plano
                  ► código + testes (E2E com Playwright) + gates + ADR + commit-and-push (sem atribuição de IA)
                  ► PR (nunca merge) + relatório; pendência bloqueante para tudo
```

| Skill             | O que faz                                                                |
| ----------------- | ------------------------------------------------------------------------ |
| `create-spec`     | prompt → `.specs/<slug>.md`                                              |
| `refine-spec`     | audita e reescreve uma spec existente                                    |
| `feature-concept` | entrevista profunda → spec + plano                                       |
| `breakdown-specs` | épico → várias specs pequenas                                            |
| `implement-me`    | spec → contexto → plano → fatias → gates → ADR → commit/push → relatório |
| `commit-and-push` | commit Conventional Commits + push                                       |

`refactor-slices` **não foi instalada** nesta fase — projeto do zero, sem código para auditar contra uma arquitetura-alvo. Para instalá-la depois: peça para rodar a Fase 4 da skill `architect-with-me` novamente, ou peça diretamente a instalação dela, informando a pasta raiz das fatias (`src/Modules`) e as regras de dependência já decididas em `ARCHITECTURE.md`.

## Mapa de `.docs/`

`AGENTS.md` (este arquivo) · `BUSINESS.md` · `ARCHITECTURE.md` · `DEVELOPMENT.md` · `QA.md` · `TESTING.md` · `OBSERVABILITY.md` · `INFRASTRUCTURE.md` · `DATA.md` · `API.md` · `SECURITY.md` · `INTEGRATIONS.md` · `ROADMAP.md` · `DESIGN.md` · `DESIGN_SYSTEM.md` · `BRAND.md` · `RULES.md`.

## Estrutura do repositório

```
/web                   → Next.js (front-end) — criado (spec 0001)
/src/Modules/...        → ASP.NET Core, monólito modular por módulo — criado (spec 0001)
.docs/                  → este mapa de documentação
.specs/                 → especificações de funcionalidade
.plans/                 → planos de implementação
.adrs/                  → decisões arquiteturais
.claude/skills/          → skills do fluxo Spec Driven (instaladas)
```

## Como pedir ajuda / confirmar antes de agir

- Pendência bloqueante (seção 8 de `RULES.md`): pare, explique, apresente opções, recomende uma, espere resposta explícita.
- Decisão de produto, dado pessoal, dinheiro, ou qualquer coisa irreversível: nunca decida sozinho.
- Dúvida sobre qual documento é a fonte de verdade: código executável > `.docs/` > `README.md` da raiz (ordem de precedência, `RULES.md` seção 1).

## Decisões e premissas

| Item                                                                                                                                                       | Estado   | Origem                                                                                                 | Impacto                                                                                                                                                                       | Dono (se pendente)          |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------- | -------- | ------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------- |
| Mapa de documentos e estrutura de pastas                                                                                                                   | decidido | G3, 2026-12-04                                                                                         | Define onde tudo mora                                                                                                                                                         | —                           |
| `refactor-slices` não instalada                                                                                                                            | decidido | G3, 2026-12-04 — projeto do zero, sem código para auditar                                              | Sem gate automático de arquitetura até ser instalada                                                                                                                          | Bruno, quando houver código |
| Referência de telas/tokens/logo em `assets/` citada na tabela "Leia antes de trabalhar"                                                                    | decidido | Adicionada em 2026-12-05, após `BRAND.md`/`DESIGN.md`/`DESIGN_SYSTEM.md` ganharem telas e tokens reais | Agente implementando UI sabe onde conferir o design aprovado antes de inventar valor                                                                                          | —                           |
| Status/estrutura do repositório atualizados para refletir a spec 0001 implementada                                                                         | decidido | Sincronização pós-merge da PR #7, 2026-12-06                                                           | Evita doc dizendo "nada implementado" com `/web`/`/src` já reais                                                                                                              | —                           |
| Mapa no navegador: MapLibre GL JS + supercluster, tiles OpenStreetMap sem chave (substitui o Google Maps JavaScript previsto; Google segue só no back-end) | decidido | Bruno Silva, 2026-12-11, ADR 0021                                                                      | Sem chave de navegador nem cobrança por carga; provedor de tiles: OpenFreeMap, confirmado por Bruno em 2026-12-14; termos e limites de uso conferidos por Bruno em 2026-12-18 | —                           |
