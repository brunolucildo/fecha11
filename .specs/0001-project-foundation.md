# 0001 — Project foundation

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída
- **Slug:** project-foundation
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p0-core-mvp-breakdown.md`; ADRs 0001–0006; `.docs/ARCHITECTURE.md`, `.docs/DEVELOPMENT.md`, `.docs/QA.md`, `.docs/DESIGN_SYSTEM.md`

## 1. Escopo

### Dentro do escopo

- Scaffold do front-end (`/web`, Next.js + TypeScript + Tailwind + shadcn/ui).
- Scaffold do back-end (`/src`, ASP.NET Core + C# + EF Core), com `/src/Modules/<Módulo>` para cada módulo (Identity, Users, Matches, Reservations, Discovery, Notifications, Media, Administration), cada um com suas próprias pastas `Domain/Application/Infrastructure/Presentation`.
- Conexão do back-end ao PostgreSQL (Supabase), com a extensão PostGIS habilitada.
- Uma migration inicial (pode ser mínima) que prove que o EF Core consegue migrar o banco.
- Um endpoint de health-check (`GET /api/v1/health`) no back-end que verifica a conexão com o banco.
- Uma página no front-end que chama o health-check e mostra o resultado (prova que front → API → banco funciona de ponta a ponta).
- Tokens de cor/tipografia (`.docs/assets/tokens.css`) aplicados ao tema do Tailwind/shadcn, nos dois temas (claro e escuro).
- Arquivos de logo/favicon (`.docs/assets/logo/`) copiados para `/web/public`, referenciados no `<head>`/manifest.
- CI (GitHub Actions) rodando, em todo PR: lint (front), analisadores do .NET (back), build dos dois, testes (ainda que vazios/mínimos nesta spec).
- Hooks de pre-commit (Husky+lint-staged no front, `dotnet format` no back), conforme `RULES.md`.

### Fora do escopo

- Qualquer entidade de domínio real (`User`, `Match` etc.) — specs 0002 em diante.
- Autenticação — specs 0002/0003.
- Provisionamento real dos serviços em nuvem (criar o projeto Supabase, o site Vercel, o serviço Render) — passo manual do responsável, documentado no "Resultado" desta spec, não validado por CI.
- Deploy automático funcionando de fato em produção — só o pipeline de CI (lint/build/test) é obrigatório aqui; o deploy contínuo (`INFRASTRUCTURE.md`) é validado quando o primeiro ambiente real existir.

## 2. Contexto

Projeto do zero: não existe `/web` nem `/src` ainda, só a documentação em `.docs/`. Toda spec seguinte depende de haver um repositório de código que já siga a arquitetura modular decidida (`ARCHITECTURE.md`, ADR 0003) e os gates básicos (`QA.md`). Sem esta spec, nenhuma outra pode ser implementada.

## 3. Necessidade de negócio

| Item | Descrição |
|---|---|
| Usuário/papel afetado | Nenhum usuário final ainda — esta spec é 100% infraestrutura de desenvolvimento |
| Decisão ou ação que muda | A partir daqui, specs de produto podem ser implementadas sobre uma base real |
| Resultado esperado | `implement-me` consegue rodar gates reais (não mais "A DEFINIR") em toda spec seguinte |
| Métrica de sucesso | Health-check end-to-end verde; CI verde em um PR de teste |

## 4. Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Front-end Next.js criado em `/web`, com Tailwind e shadcn/ui configurados | Must | Given o repositório clonado, When rodar o comando de dev do front, Then a aplicação sobe localmente sem erro |
| R2 | Back-end ASP.NET Core criado em `/src`, com a estrutura `/src/Modules/<Módulo>/{Domain,Application,Infrastructure}` para os 8 módulos de `ARCHITECTURE.md` | Must | Given o repositório clonado, When rodar o comando de build do back, Then compila sem erro e as 8 pastas de módulo existem |
| R3 | Camada de apresentação (API) organizada por módulo, dentro de um host único | Must | Given o back compilado, When inspecionar o projeto, Then cada módulo tem sua própria pasta `Presentation` com seus controllers, e um projeto `/src/Api` compõe o host (DI, middleware, Swagger) sem conter regra de negócio |
| R4 | Conexão com PostgreSQL+PostGIS via EF Core | Must | Given a connection string configurada, When rodar a migration inicial, Then o banco é migrado sem erro e a extensão `postgis` está habilitada |
| R5 | Endpoint `GET /api/v1/health` | Must | Given o back no ar, When chamar o endpoint, Then retorna 200 com um payload que inclui o status da conexão com o banco |
| R6 | Página de health-check no front | Must | Given o front no ar apontando para o back, When abrir a página, Then ela mostra o resultado real do health-check (não mockado) |
| R7 | Tokens de design aplicados ao tema | Must | Given o tema configurado, When alternar claro/escuro, Then as cores usadas são as de `tokens.css`, não valores hardcoded |
| R8 | Logo/favicon em `/web/public` | Must | Given o front no ar, When abrir no navegador, Then o favicon e os ícones batem com `.docs/assets/logo/` |
| R9 | CI com lint+build+testes nos dois projetos | Must | Given um PR aberto, When o workflow do GitHub Actions roda, Then lint, build e testes (mesmo que triviais) executam e o resultado aparece no PR |
| R10 | Hooks de pre-commit configurados | Should | Given um commit local com código mal formatado, When tentar commitar, Then o hook corrige/bloqueia conforme `RULES.md` |

## 5. Fluxos e estados

- **Caminho feliz:** dev clona o repo → instala dependências → sobe front e back localmente → abre a página de health-check → vê "banco conectado".
- **Vazio:** não se aplica (não há dado de usuário nesta spec).
- **Carregando:** página de health-check mostra um estado de carregamento enquanto aguarda a resposta do back.
- **Erro:** se o banco estiver inacessível, o endpoint de health-check retorna um status de erro claro (não 500 genérico), e a página do front exibe isso de forma legível.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** não se aplica.

## 6. Acceptance Criteria

- [ ] Given o repositório clonado do zero, When seguir os comandos documentados em `AGENTS.md`/`QA.md`, Then front e back sobem localmente.
- [ ] Given o front e o back no ar, When abrir a página de health-check, Then ela mostra que o banco está conectado.
- [ ] Given um PR aberto com uma mudança trivial, When o CI roda, Then lint, build e testes executam e aparecem no PR.
- [ ] Given o tema claro e o escuro, When alternar entre eles, Then as cores vêm de `tokens.css`, nunca hardcoded.
- [ ] Given um commit local com código mal formatado, When tentar commitar, Then o hook de pre-commit corrige ou bloqueia (R10).

## 7. O que fazer

1. Criar `/web` com Next.js + TypeScript + Tailwind + shadcn/ui.
2. Criar `/src` com a solução ASP.NET Core: um projeto por módulo (ou pasta por módulo dentro de uma solução única — decisão de organização de projeto `.csproj` é de implementação, não de spec) seguindo `/src/Modules/<Módulo>/{Domain,Application,Infrastructure}`, mais `/src/Api` como host.
3. Configurar EF Core apontando para o Postgres (Supabase), habilitar PostGIS, criar a primeira migration.
4. Implementar `GET /api/v1/health`.
5. Criar a página de health-check no front, consumindo o endpoint real.
6. Portar os tokens de `.docs/assets/tokens.css` para o tema do Tailwind (claro/escuro) e os shadcn/ui components base.
7. Copiar os arquivos de `.docs/assets/logo/` para `/web/public` e referenciá-los.
8. Configurar GitHub Actions (lint, build, test para os dois projetos).
9. Configurar Husky+lint-staged (front) e `dotnet format` (back) como pre-commit.

## 8. O que não fazer

- Não criar nenhuma entidade de domínio real nesta spec.
- Não implementar autenticação.
- Não deixar segredo (connection string real) commitado — usar variável de ambiente.
- Não inventar comando de CI que não foi de fato testado rodando.

## 9. Riscos e dependências

| Tipo | Descrição | Mitigação |
|---|---|---|
| Dependência | Projeto Supabase precisa existir (provisionamento manual, fora do escopo de código) | Documentar o passo manual no "Resultado"; sem ele, usar Postgres local para dev |
| Dependência | Versões exatas de Next.js/.NET não foram informadas | Escolher as versões estáveis mais recentes no momento da implementação e registrar no `ARCHITECTURE.md` |
| Risco | Decisão de organização física dos projetos `.csproj` (um por módulo vs. um só com pastas) pode exigir retrabalho se errada | Optar pela forma mais simples (uma solution, projetos por camada técnica dentro dela) e documentar a escolha real no relatório desta spec |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** comandos reais de build/dev/test de front e back, documentados em `AGENTS.md`/`QA.md` ao final desta spec, todos executando com sucesso.
- **Evidência esperada:** saída real dos comandos (não simulada) + captura de tela ou texto da página de health-check mostrando "banco conectado".
- **Comportamento observável:** um PR de teste passa pelo CI com todos os gates verdes.
- **Passo manual do responsável (fora do CI):** criar o projeto Supabase (Postgres+PostGIS+Storage), o site Vercel e o serviço Render, e configurar as variáveis de ambiente correspondentes — provisionamento real em nuvem ainda pendente (passo manual do responsável); os nomes exatos das variáveis já são conhecidos: `ConnectionStrings__Fecha11Db` (back-end) e `NEXT_PUBLIC_API_URL` (front-end).

## 11. Perguntas abertas e premissas

| Pergunta/Premissa | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Camada Presentation/API organizada por módulo, com um host `/src/Api` fino compondo tudo (premissa, default conservador aplicado) | Define a estrutura de pastas de toda spec de back-end seguinte | Não | Bruno (confirmar ou ajustar ao revisar o PR desta spec) |
| Versões exatas de Next.js/.NET/EF Core (A DEFINIR) | Nenhum — usar as estáveis mais recentes no momento da implementação | Não | Quem implementa, registrando a versão escolhida |
| Ambiente de desenvolvimento local usa Postgres local ou o Supabase de desenvolvimento diretamente | Afeta o setup de dev de todo mundo | Não | Bruno, pode decidir durante a implementação |

## 12. Refinamento

| Data | O que mudou | Motivo |
|---|---|---|
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote) | Primeira spec do épico `p0-core-mvp` |
| 2026-12-05 | Adicionado item de Acceptance Criteria para R10 (hooks de pre-commit) | Requisito Must sem checklist correspondente nos critérios de aceite |
