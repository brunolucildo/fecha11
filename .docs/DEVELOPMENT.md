# Desenvolvimento — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo.
> **Status:** implementado — specs `0001`–`0039` mescladas na `main` (assinatura do organizador desligada em produção (`Billing:Provider=None`; o adaptador Stripe da spec `0039` está implementado, sem evidência em sandbox))
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## Princípios

- Regras de negócio vivem em Domain/Application; controllers são finos.
- Nenhum módulo acessa diretamente o `DbContext` ou entidades internas de outro módulo (ver `ARCHITECTURE.md`).
- Endpoints transversais do host, como o health-check, ficam em `Fecha11.Api`, não em um módulo (ver `ARCHITECTURE.md`).
- Capacidade de partida nunca é validada só no front-end — toda regra de concorrência (reservas, capacidade, lista de espera) é garantida transacionalmente no banco.
- Sem abstração especulativa: não criar interface, camada ou configuração para um cenário hipotético que ninguém pediu.

## Arquitetura de código

Dentro de cada módulo (`src/Modules/<Módulo>`):

| Camada           | Contém                                                   | Depende de          |
| ---------------- | -------------------------------------------------------- | ------------------- |
| Domain           | Entidades, value objects, regras de negócio puras        | Nada                |
| Application      | Casos de uso, interfaces que Infrastructure implementa   | Domain              |
| Infrastructure   | EF Core, repositórios, integrações externas              | Application, Domain |
| Presentation/API | Controllers, DTOs de entrada/saída, validação de request | Application         |

Nomeação: identificadores de código (classes, namespaces, rotas) em **inglês** (decidido). Ex.: `MatchOccurrence`, `ReservationService`, `/api/v1/matches/{id}/reservations`.

## Convenções por linguagem/framework

**Back-end (C#/ASP.NET Core):**

- Analisadores padrão do .NET (sugestão aprovada); `dotnet format` roda no pre-commit.
- DTOs de entrada/saída não reaproveitam entidades de domínio diretamente.

**Front-end (Next.js/TypeScript):**

- ESLint + Prettier (sugestão aprovada); rodam via Husky + lint-staged no pre-commit.
- npm como gerenciador de pacotes, sem ferramenta de monorepo (Nx/Turborepo) — escolha do responsável, mesmo sendo pnpm a sugestão inicial.
- Componentes shadcn/ui como base do design system (ver `DESIGN_SYSTEM.md`).

## Tratamento de erros, logs e observabilidade no código

- Erros de API seguem o formato **Problem Details (RFC 7807)** (sugestão aprovada).
- Logging com `Microsoft.Extensions.Logging` (console; níveis em `appsettings`); sem Serilog nem sink de arquivo (Serilog/campos estruturados ⚠ A DEFINIR); sem ferramenta de APM paga no MVP.
- **Nunca logar:** senha, token de sessão, endereço completo, data de nascimento completa, telefone (decidido). Ver `OBSERVABILITY.md` para o detalhamento dos sinais.

## Dados: migrations e acesso

- EF Core Migrations é a única forma de alterar o schema.
- Mudança de schema que afete reservas, capacidade ou waitlist é **pendência bloqueante por definição** — exige ADR e teste automatizado específico antes de implementar (ver `RULES.md`, seção 8).
- Acesso a dados de outro módulo só via o contrato público que esse módulo expõe (ver `ARCHITECTURE.md`).

## Acessibilidade e responsividade

- Nível exigido: **WCAG AA** (decidido).
- Mobile-first; layout responsivo obrigatório (web + PWA).
- Tema escuro obrigatório desde o MVP (decisão do responsável, divergindo da sugestão mais simples de tema único) — ver `DESIGN.md`/`DESIGN_SYSTEM.md` para os tokens de cada tema.

## Testes (resumo — detalhe em `TESTING.md`)

- Sem meta percentual de cobertura.
- Toda regra de negócio crítica (reservas, concorrência de capacidade, waitlist, aprovação) tem teste automatizado obrigatório.
- Playwright cobre as jornadas críticas de ponta a ponta.
- TDD não é obrigatório.

## Dependências

Nenhuma dependência nova entra sem justificar: o problema que resolve, a alternativa considerada e o custo (peso, manutenção, licença). Preferir o que já está na stack aprovada antes de adicionar algo novo.

## Definição de pronto

Uma fatia de implementação está pronta quando:

- O requisito tem critério de aceite verificado (teste automatizado passando).
- Os gates obrigatórios de `QA.md` passam.
- Não há regra de negócio crítica sem teste.
- A documentação (spec/plano/ADR, quando aplicável) foi atualizada na mesma mudança.

## Anti-padrões proibidos

- Validar capacidade de partida só no front-end.
- Acessar `DbContext` ou entidade de outro módulo diretamente.
- Commitar segredo, `.env` ou credencial.
- Alterar teste para fazê-lo passar sem corrigir a causa (só o papel Tester pode alterar teste, com justificativa — ver `RULES.md`).
- Adicionar dependência sem justificar.

## Convenções de API e idioma

- REST, versionado por URL: `/api/v1/...` (sugestão aprovada).
- Erros em Problem Details (RFC 7807).
- Rotas em inglês, kebab-case: ex. `/api/v1/matches/{id}/reservations`.
- Detalhamento completo (paginação, idempotência, rate limit) em `API.md`.

## Decisões e premissas

| Item                                                                                 | Estado                                        | Origem                                              | Impacto                                           | Dono (se pendente) |
| ------------------------------------------------------------------------------------ | --------------------------------------------- | --------------------------------------------------- | ------------------------------------------------- | ------------------ |
| Camadas por módulo, nomeação em inglês                                               | decidido                                      | Rodada de arquitetura, 2026-12-04                   | Estrutura de todo o código                        | —                  |
| npm sem monorepo tool                                                                | decidido (divergiu da sugestão de pnpm)       | Rodada de stack remanescente, 2026-12-04            | Gerenciador de pacotes do front-end               | —                  |
| Convenções de API (REST/v1, Problem Details, kebab-case)                             | sugestão aprovada                             | Rodada de fechamento de arquitetura, 2026-12-04     | Contrato de toda a API                            | —                  |
| WCAG AA                                                                              | decidido                                      | Rodada de UI/marca, 2026-12-04                      | Define checklist de acessibilidade em QA.md       | —                  |
| Tema escuro obrigatório no MVP                                                       | decidido (divergiu da sugestão de tema único) | Rodada de UI/marca, 2026-12-04                      | Dobra o escopo de tokens de design desde o início | —                  |
| Local onde a camada Presentation/API mora (por módulo, `Fecha11.Api` como host fino) | decidido                                      | Fatia 2 da spec `0001-project-foundation`, ADR 0007 | Estrutura física de todo o back-end               | —                  |
