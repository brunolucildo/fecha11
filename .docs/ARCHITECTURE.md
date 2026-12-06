# Arquitetura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** parcialmente implementado — fundação do projeto (spec `0001-project-foundation`); demais módulos ainda são alvo
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Visão em uma frase

Monólito modular (ASP.NET Core + Next.js) organizado por módulo de negócio, com PostgreSQL+PostGIS como fonte de verdade, pensado para rodar inteiramente em free tiers até o produto validar tração.

## Escopo do alvo

A fundação do projeto (spec `0001-project-foundation`: scaffold de `/web` e `/src`, health-check, CI, hooks de pre-commit) já está implementada. **Nada além disso está implementado ainda** — o restante deste documento é o alvo que as specs e planos seguintes devem seguir.

## Stack

| Camada | Escolha | Versão | Papel |
|---|---|---|---|
| Front-end | Next.js + React + TypeScript + Tailwind CSS + shadcn/ui | Next.js 16.5.0, React 19.3.1, TypeScript ^5, Tailwind CSS 4.3.3 — confirmado em `web/package.json` (Fatia 1) | UI web responsiva + PWA |
| Back-end | ASP.NET Core + C# + Entity Framework Core | .NET 10 LTS, SDK `10.0.404` (fixado em `global.json`, Fatia 2); EF Core/Npgsql 10.0.0 (`Npgsql.EntityFrameworkCore.PostgreSQL`, confirmado em `src/Api/Fecha11.Api.csproj`) | API REST, regras de negócio, acesso a dados |
| Banco | PostgreSQL + PostGIS | `postgis/postgis:17-3.5` (Postgres 17 + PostGIS 3.5) em desenvolvimento local via Docker (Fatia 2); versão gerenciada pelo Supabase em produção ainda A DEFINIR no provisionamento — dono: Bruno | Fonte de verdade; PostGIS para busca geográfica (ADR 0001) |
| Autenticação | ASP.NET Core Identity | — | E-mail/senha com verificação obrigatória (ADR 0002); sem login social no MVP |
| Jobs em background | Hangfire, com PostgreSQL como storage | — | Lembretes de partida, e-mails assíncronos, futura promoção de lista de espera |
| Hospedagem | Vercel (front) + Render free tier (back) + Supabase (Postgres + Storage) | — | Escolhido por restrição de orçamento zero (ADR 0005) |
| E-mail transacional | Resend | — | Verificação de e-mail, recuperação de senha, notificações |
| Testes back-end | xUnit + testes de integração | xUnit 2.9.3 — confirmado em `src/Tests/Fecha11.Api.Tests/Fecha11.Api.Tests.csproj` (Fatia 2/3) | Regras de negócio críticas |
| Testes front-end | Vitest | 5.1.2 — confirmado em `web/package.json` (Fatia 1) | Unitário/componente |
| Testes E2E | Playwright | 1.65.2 (`@playwright/test`) — confirmado em `web/package.json` (Fatia 3) | Jornadas críticas (regra fixa do fluxo) |
| Verificação de arquitetura | NetArchTest | ⚠ A DEFINIR: ainda não implementado (não há gate de arquitetura no código nem no CI) — dono: Bruno, quando houver código suficiente para auditar | Gate automático da regra de dependência entre módulos |
| Documentação de API | OpenAPI/Swagger | — | Contrato publicado da API REST |

## Estrutura de pastas e limites entre módulos

```
/web                      → Next.js (front-end)
/src
  /Modules
    /Identity             → autenticação, verificação de e-mail, sessão
    /Users                → perfil, preferências esportivas
    /Matches               → partidas, ocorrências, categorias, níveis de competição
    /Reservations          → reservas, aprovação manual/automática, capacidade, lista de espera
    /Discovery              → busca, filtros, ordenação, distância (usa PostGIS)
    /Notifications          → in-app e e-mail (via Hangfire + Resend)
    /Media                 → upload de imagens, integração Google Places
    /Administration         → moderação, denúncias
  /Shared                  → contratos públicos entre módulos (interfaces, eventos de domínio, DTOs compartilhados)
```

Cada pasta em `/Modules` é **vertical**: contém suas próprias camadas Domain/Application/Infrastructure. **Decidido (Fatia 2):** a Presentation (controllers) vive **dentro de cada módulo** (`src/Modules/<Módulo>/Presentation`, como pasta do mesmo `.csproj` do módulo, não um sub-projeto separado); `src/Api` é o host fino que só compõe tudo (`Program.cs`, DI, middleware, Swagger, `DbContext`), sem controllers nem regra de negócio próprios. Ver ADR 0007.

**Exceção registrada (Fatia 3):** endpoints transversais do host — como o health-check (`GET /api/v1/health`) — e o `DbContext` compartilhado atual (`Fecha11DbContext`) vivem em `Fecha11.Api/Infrastructure` e `Fecha11.Api/Presentation/Controllers`, não dentro de um módulo. Isso não contradiz a frase acima ("sem controllers nem regra de negócio próprios"): health-check e `DbContext` do host são infraestrutura transversal do host, não regra de negócio de um módulo específico (ver `DEVELOPMENT.md`). **Pergunta em aberto, não decidida agora:** quando os módulos (a partir da spec `0002`, ex. `Identity`) precisarem de persistência própria, se cada módulo terá seu próprio `DbContext` ou se todos continuarão compartilhando o `DbContext` do host — decisão a tomar quando essa necessidade for implementada, não antes.

**Regra de dependência entre módulos (decidida, ADR 0003):** um módulo só pode se comunicar com outro através de contratos públicos — interfaces expostas em `/Shared` ou eventos de domínio. Nenhum módulo acessa diretamente o `DbContext` ou as entidades internas de outro módulo. Essa regra será verificada automaticamente por NetArchTest (gate em `QA.md`).

**Raiz das fatias para a skill `refactor-slices`:** `src/Modules` — ainda não aplicável, porque a skill não foi instalada nesta fase (projeto do zero, sem código para auditar). Ver `AGENTS.md` para como ativá-la depois.

## Arquitetura-alvo (camadas dentro de cada módulo)

Dentro de cada módulo, por camada, de dentro para fora:

1. **Domain** — entidades, value objects, regras de negócio puras. Não depende de nenhuma outra camada.
2. **Application** — casos de uso, orquestração, interfaces que a Infrastructure implementa. Depende só de Domain.
3. **Infrastructure** — EF Core, repositórios, integrações externas (Google Maps, Resend, Supabase Storage, Hangfire). Depende de Application e Domain; implementa as interfaces que Application define.
4. **Presentation/API** — controllers, DTOs de entrada/saída, validação de request. Depende só de Application (nunca de Infrastructure diretamente; a injeção de dependência resolve a implementação).

## Dados e multi-tenancy

**Single-tenant** (decidido, ADR 0004): não há coluna ou chave de isolamento por organização em nenhuma entidade. Uma única base de usuários e partidas.

Entidades principais (detalhamento completo em `DATA.md`): `User`, `UserProfile`, `UserPreference`, `SportCategory`, `CompetitionLevel`, `Match`, `MatchOccurrence`, `MatchLocation`, `MatchReservation`, `MatchWaitlist`, `MatchImage`, `Notification`, `UserReport`.

## Integrações

Detalhamento completo em `INTEGRATIONS.md`. Resumo:

- **Google Maps Platform** — geocodificação, busca de endereço, imagens de local (Google Places), respeitando termos de atribuição.
- **Resend** — envio de e-mail transacional.
- **Supabase Storage** — upload de imagens de partida (S3-compatível).

## Decisões já tomadas

| Decisão | ADR |
|---|---|
| Banco de dados: PostgreSQL + PostGIS | `.adrs/0001-banco-postgres-postgis.md` |
| Autenticação: ASP.NET Core Identity, só e-mail/senha | `.adrs/0002-autenticacao-identity.md` |
| Estilo arquitetural: Monólito Modular por módulo, regra de dependência por contratos públicos | `.adrs/0003-monolito-modular-por-modulo.md` |
| Single-tenant | `.adrs/0004-single-tenant.md` |
| Hospedagem 100% free tier (Vercel + Render + Supabase) | `.adrs/0005-hospedagem-free-tier.md` |
| Padrão de testes (pirâmide pragmática, Playwright, sem TDD obrigatório) | `.adrs/0006-padrao-de-testes.md` |

## Dívidas e lacunas conhecidas

- Versão do Postgres gerenciada pelo Supabase em produção ainda A DEFINIR (confirmar no provisionamento real, fora do escopo de código).
- NetArchTest ainda não implementado — gate 7 de `QA.md` continua "A DEFINIR" até existir.
- `refactor-slices` não foi instalada nesta fase (sem código suficiente para auditar); a arquitetura-alvo acima é a referência para quando ela for ativada.

## Regras ao evoluir a arquitetura

- Nova categoria esportiva ou nível de competição: adicionar ao enum/tabela existente, nunca criar módulo novo só para isso.
- Mudança de schema de dados que afete reservas, capacidade ou waitlist: regra de negócio crítica — qualquer mudança exige ADR e teste automatizado específico (ver `QA.md`).
- Nenhum módulo pode importar `DbContext` de outro módulo — violação é bloqueante (gate automático, quando implementado).

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| Stack geral | decidido | PRD + confirmação explícita (decisão cara de reverter) | Base de todo o desenvolvimento | — |
| Monólito modular por módulo, regra de contratos públicos | decidido | Rodada de arquitetura, 2026-12-04 | Define estrutura de pastas e gate de CI futuro | — |
| Single-tenant | decidido | Esclarecido após resposta ambígua, 2026-12-04 | Modelo de dados sem isolamento por organização | — |
| Gate automático de dependência (NetArchTest) | decidido (sugestão aprovada) | Rodada de arquitetura, 2026-12-04 | Vira gate-alvo em QA.md e uma das primeiras specs | — |
| Versões de dependências | decidido | Confirmadas nos manifestos reais (`package.json`, `.csproj`, `global.json`) — Fatias 1–4 | Registradas na tabela "Stack" acima | — |
| Localização da camada Presentation/API | decidido | Fatia 2, ADR 0007 | Presentation dentro de cada módulo; `src/Api` como host fino | — |
