# Arquitetura — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** alvo (projeto novo: nada implementado)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Visão em uma frase

Monólito modular (ASP.NET Core + Next.js) organizado por módulo de negócio, com PostgreSQL+PostGIS como fonte de verdade, pensado para rodar inteiramente em free tiers até o produto validar tração.

## Escopo do alvo

Projeto do zero: **nada abaixo está implementado ainda**. Tudo neste documento é o alvo que as specs e planos devem seguir.

## Stack

| Camada | Escolha | Versão | Papel |
|---|---|---|---|
| Front-end | Next.js + React + TypeScript + Tailwind CSS + shadcn/ui | ⚠ A DEFINIR: nenhuma versão foi informada — impacto: nenhum, confirmar no `package.json` quando o projeto for criado — dono: Bruno | UI web responsiva + PWA |
| Back-end | ASP.NET Core + C# + Entity Framework Core | ⚠ A DEFINIR: conferir no `.csproj`/`global.json` quando o projeto for criado — dono: Bruno | API REST, regras de negócio, acesso a dados |
| Banco | PostgreSQL + PostGIS | ⚠ A DEFINIR: versão do Postgres gerenciada pelo Supabase, conferir no provisionamento — dono: Bruno | Fonte de verdade; PostGIS para busca geográfica (ADR 0001) |
| Autenticação | ASP.NET Core Identity | — | E-mail/senha com verificação obrigatória (ADR 0002); sem login social no MVP |
| Jobs em background | Hangfire, com PostgreSQL como storage | — | Lembretes de partida, e-mails assíncronos, futura promoção de lista de espera |
| Hospedagem | Vercel (front) + Render free tier (back) + Supabase (Postgres + Storage) | — | Escolhido por restrição de orçamento zero (ADR 0005) |
| E-mail transacional | Resend | — | Verificação de e-mail, recuperação de senha, notificações |
| Testes back-end | xUnit + testes de integração | ⚠ A DEFINIR: versão | Regras de negócio críticas |
| Testes front-end | Vitest | ⚠ A DEFINIR: versão | Unitário/componente |
| Testes E2E | Playwright | ⚠ A DEFINIR: versão | Jornadas críticas (regra fixa do fluxo) |
| Verificação de arquitetura | NetArchTest | ⚠ A DEFINIR: versão | Gate automático da regra de dependência entre módulos |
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

Cada pasta em `/Modules` é **vertical**: contém suas próprias camadas Domain/Application/Infrastructure. A API (Presentation) pode viver centralizada ou dentro de cada módulo — ⚠ A DEFINIR: detalhar ao escrever a primeira spec que cria a fundação do projeto — dono: Bruno (não crítico, não bloqueia o restante da arquitetura).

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

- Nenhuma versão de dependência foi informada; todas ficam A DEFINIR até o projeto existir (conferir manifestos).
- Localização exata da camada de Presentation/API (centralizada vs. por módulo) — A DEFINIR, não bloqueante.
- `refactor-slices` não foi instalada nesta fase (sem código para auditar); a arquitetura-alvo acima é a referência para quando ela for ativada.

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
| Versões de dependências | A DEFINIR | Não informadas no PRD | Nenhum, até o projeto existir | Bruno |
| Localização da camada Presentation/API | A DEFINIR | Não decidido | Pequeno, resolve-se na spec de fundação | Bruno |
