# Plano — Project foundation

- **Status:** concluído
- **Slug:** project-foundation
- **Spec:** `.specs/0001-project-foundation.md`
- **Data:** 2026-12-05

## Contexto

Projeto do zero: não existe `/web` nem `/src` ainda. Esta é a primeira spec do épico `p0-core-mvp` e não depende de nenhuma outra.

## Objetivo

Front-end (Next.js) e back-end (ASP.NET Core) rodando localmente, conectados ao banco (PostgreSQL+PostGIS), com a estrutura de módulos da arquitetura-alvo, CI básico e os assets de marca aplicados.

## Não-objetivos

Nenhuma entidade de domínio real, autenticação, ou deploy em produção real (ver "Fora do escopo" da spec).

## Usuários e permissões

Não se aplica — spec de infraestrutura de desenvolvimento, sem usuário final.

## Fluxos e estados

Ver spec, seção 5. Resumo: dev sobe front+back localmente → página de health-check mostra "banco conectado" (ou um erro claro se não conectar).

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1–R10 | Ver `.specs/0001-project-foundation.md`, seção 4 (não duplicado aqui) | Must/Should | Ver spec |

## Contratos de dados

Nenhuma entidade de domínio nesta spec. Só a infraestrutura de EF Core/migrations e uma tabela/consulta trivial de health-check.

## Integrações

PostgreSQL+PostGIS (Supabase em produção; local/Docker para desenvolvimento, premissa da própria spec, seção 9).

## Decisões e premissas

- **Decisão (já na spec):** Presentation/API organizada por módulo, com `/src/Api` como host fino compondo tudo.
- **Decisão (Advisor, antes da Fatia 2):** um `.csproj` **por módulo** (não por camada) — `Fecha11.Modules.<Módulo>` contendo `Domain/Application/Infrastructure` como pastas internas, não sub-projetos. Mais simples que granularizar por camada (evitaria 24+ projetos), e ainda permite checar "só contratos públicos" via `ProjectReference` (um módulo nunca referencia o `.csproj` de outro, só `Fecha11.Shared`) e via NetArchTest (namespaces). Resolve a aparente contradição entre a seção 9 da spec ("projetos por camada técnica") e o ADR 0003 (organização vertical) — vence o ADR, por ser a decisão estrutural já aceita. Isso muda estrutura de pastas: vira ADR (ver "Abordagem").
- **Decisão (Advisor):** tema claro/escuro via `next-themes` (padrão para App Router do Next.js; evita reimplementar troca de tema e leitura de `prefers-color-scheme`). Dependência nova justificada: pequena (~1kB), resolve exatamente R7, sem alternativa mais simples no ecossistema Next.js.
- **Decisão (Advisor):** estado de erro do health-check quando o banco está fora: `503` + Problem Details (`.docs/API.md`), não um 500 genérico.
- **Premissa:** desenvolvimento local usa PostgreSQL via Docker (imagem `postgis/postgis`), não o Supabase de produção — mais rápido de validar, sem depender de provisionamento externo. Supabase real fica para quando o responsável provisionar (passo manual, fora desta spec).
- **Premissa:** versões exatas (Next.js, .NET, EF Core) — as estáveis mais recentes disponíveis no ambiente no momento da implementação, registradas abaixo em "Arquivos previstos"/relatório final.
- **Dúvida em aberto:** nenhuma bloqueante.

### Achados do Advisor incorporados (antes da Fatia 1)

1. R8/PWA: a spec pede referência no `<head>`/manifest — Fatia 1 inclui `manifest.json` com os ícones 192/512 de `.docs/assets/logo/png/`.
2. R7 sem prova: Fatia 1 inclui alternância de tema via `next-themes` + verificação manual de que nenhuma cor hex/rgb está hardcoded fora do arquivo de tokens do tema.
3. Testes do front: Fatia 1 instala Vitest com um teste mínimo (o CI da Fatia 4 vai precisar dele).

## Abordagem

1. Front-end scaffold (Next.js + TS + Tailwind + shadcn/ui), tokens de marca, logo/favicon, manifest PWA, `next-themes`, Vitest.
2. Back-end scaffold: solução .NET com um `.csproj` por módulo (`Fecha11.Modules.<Módulo>`, pastas `Domain/Application/Infrastructure` dentro), `Fecha11.Shared` (contratos entre módulos) e `Fecha11.Api` (host fino). Registrar ADR 0007 para essa estrutura física (muda estrutura de pastas, ADR 0003 já decidiu o "por módulo" conceitual, esta é a materialização em `.csproj`). Conexão com Postgres+PostGIS local (Docker), migration inicial, `.env.example`/user-secrets para a connection string.
3. Health-check de ponta a ponta: endpoint com contrato de erro `503`+Problem Details quando o banco falha; página consumindo via `NEXT_PUBLIC_API_URL`, com CORS liberado para o front local; teste E2E mínimo (Playwright) do caminho feliz.
4. CI (GitHub Actions): lint + build + test dos dois projetos, com um service container `postgis/postgis` para os testes de integração do back.
5. Hooks de pre-commit configurados na **raiz** do repositório (`core.hooksPath`, já que `.git` fica na raiz e não dentro de `/web`): Husky+lint-staged restrito a `/web/**`, `dotnet format` restrito a `/src/**`, no mesmo hook.
6. Atualizar `AGENTS.md` (comandos reais), `QA.md` (como subir o ambiente, gates com comando real) e `ARCHITECTURE.md` (versões reais escolhidas) na mesma entrega — não ficam mais "nenhum ainda"/"A DEFINIR" depois desta spec.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Front-end scaffold + tokens + logo + manifest + tema + Vitest | R1, R7, R8 | `next build`; lint; `vitest run` (teste mínimo) | concluída — build/lint/teste passaram (Dev); verificado de forma independente pelo Tester (7/7), ver relatório em `web/` |
| 2 | Back-end scaffold (.csproj por módulo + Shared + Api) + banco + migration + ADR 0007 | R2, R3, R4 | `dotnet build`; teste de integração conectando ao Postgres local (Docker) | concluída — build 0 erros, Postgres+PostGIS local (Docker) saudável, migration `InitialCreate` aplicada, teste de integração real (sem mock) passando; verificado de forma independente pelo Tester (10/10). ADR 0007 criado como `proposto`, aguardando aceite de Bruno. Pendências não bloqueantes: 4 avisos NU1902/NU1903 (`System.Security.Cryptography.Pkcs` 9.0.0, vulnerabilidade conhecida em dependência transitiva) |
| 3 | Health-check de ponta a ponta (com contrato de erro 503+Problem Details) | R5, R6 | Teste de integração do endpoint (sucesso e falha de banco); Playwright no caminho feliz | concluída — `GET /api/v1/health` real (200/`healthy` com banco acessível, 503+Problem Details com banco inacessível), CORS liberado só em dev, página `/health` com estados carregando/sucesso/erro e `aria-live`; 3/3 testes de integração e 1/1 E2E Playwright (sobe front+back via `webServer`, contra Postgres real) passando. Verificado de forma independente pelo Tester (11/12 ✅ na primeira rodada; o 12º item, que apontava a senha de dev local `fecha11_dev_only` literal em `docker-compose.yml`/`PostgisConnectionTests.cs`, foi resolvido por não ser segredo pela política já registrada em `RULES.md` §3 — "credenciais de desenvolvimento documentadas... não são segredo" —, mesmo padrão já aprovado sem ressalva na Fatia 2) |
| 4 | CI (GitHub Actions, com service container postgis) | R9 | Gates executando no PR real desta spec (aberto por `commit-and-push` ao final) | concluída — `.github/workflows/ci.yml` com jobs `front`/`back`, service container `postgis/postgis:17-3.5`; todos os steps do workflow validados rodando localmente (incluindo o back simulando ausência de `user-secrets`, só com as env vars do job); `QA.md`/`AGENTS.md`/`ARCHITECTURE.md` atualizados com comandos/versões reais. Verificado de forma independente pelo Tester (9/9). A execução real no GitHub só ocorre quando o PR desta spec for aberto, ao final |
| 5 | Hooks de pre-commit (raiz do repo, `core.hooksPath`) | R10 | Commit de teste com código mal formatado sendo corrigido/bloqueado pelo hook | concluída — hook único em `.husky/pre-commit` (`core.hooksPath` setado via `prepare` no `web/package.json`), lint-staged (ESLint+Prettier) restrito a `web/**`, `dotnet format --include` restrito aos `.cs` staged em `src/**`; autofix e bloqueio provados nos dois lados com commits de teste (desfeitos depois, histórico limpo). Verificado de forma independente pelo Tester (8/8). Observação não bloqueante: `dotnet format` deixou finais de linha mistos (CRLF/LF) no `.cs` reformatado — vale revisitar `.editorconfig`/`.gitattributes` depois |

## Arquivos previstos

- `/web/**` — Next.js, criado do zero (`create-next-app`); `/web/public/manifest.json`, ícones.
- `/src/Modules/<Módulo>/Fecha11.Modules.<Módulo>.csproj` (×8), `/src/Shared/Fecha11.Shared.csproj`, `/src/Api/Fecha11.Api.csproj` — solução ASP.NET Core, criada do zero.
- `.adrs/0007-estrutura-fisica-de-projetos-por-modulo.md`.
- `.github/workflows/ci.yml` — pipeline de CI, com service container `postgis/postgis`.
- `.husky/**` (raiz), `/web/.lintstagedrc*` — hooks de pre-commit.
- `/src/.editorconfig` — formatação do back.
- `.env.example` (raiz ou `/web` e `/src`, conforme couber).
- `.docs/AGENTS.md`, `.docs/QA.md`, `.docs/ARCHITECTURE.md` — atualizados com comandos reais e versões.

## Testes

- **Unitário:** não há regra de negócio nesta spec; sem teste unitário de domínio.
- **Integração:** conexão com banco (migration real), endpoint de health-check (sucesso e falha simulada de banco → 503+Problem Details).
- **E2E:** 1 teste Playwright mínimo do caminho feliz da página de health-check (regra fixa — não é "fora de escopo", é o primeiro E2E do projeto, propositalmente pequeno).
- **Manual:** checklist de `QA.md` (responsividade, teclado, tema claro/escuro) aplicado à única página existente (health-check).

## Riscos e rollback

- **Risco:** Docker não disponível/rodando localmente para o Postgres de desenvolvimento. **Mitigação:** pausar e pedir para o responsável iniciar o Docker Desktop antes da Fatia 2.
- **Como reverter:** projeto do zero — reverter é apagar `/web` e `/src` e as pastas de CI/hooks; sem dado de produção em jogo.

## Critério de pronto

- [ ] Front e back sobem localmente.
- [ ] Health-check real (não mockado) funcionando de ponta a ponta, incluindo o caminho de erro (503+Problem Details).
- [ ] CI configurado; evidência real de execução vem do PR real desta spec (não um PR de teste à parte).
- [ ] Hooks de pre-commit funcionando, rodando na raiz do repositório.
- [ ] `AGENTS.md`/`QA.md`/`ARCHITECTURE.md` atualizados com os comandos e versões reais (deixam de ser "nenhum ainda"/"A DEFINIR").
- [ ] ADR 0007 registrado para a estrutura física de projetos por módulo.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Docker Desktop precisa estar rodando para a Fatia 2 (banco) | Médio — pausa a fatia até resolver | Sim, só para a Fatia 2 especificamente | Bruno |
