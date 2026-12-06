# 0007 — Estrutura física de projetos por módulo (.csproj) e versão do .NET

- **Status:** proposto (decisão de conteúdo já aprovada pelo Advisor e registrada no plano antes da Fatia 2; aguarda aceite explícito de Bruno Silva para virar "aceito", conforme `.docs/RULES.md` seção 5)
- **Data:** 2026-12-05

## Contexto

O ADR 0003 já havia decidido o estilo arquitetural (monólito modular, organizado por módulo, com regra de dependência por contratos públicos), mas não a materialização física em projetos `.csproj`. A seção 9 da spec `0001-project-foundation` sugeria "um projeto por camada técnica" como opção de implementação, o que contradiria a organização vertical do ADR 0003. O plano da spec (seção "Decisões e premissas") já havia resolvido essa aparente contradição a favor do ADR 0003, antes do início desta fatia — este ADR só registra formalmente essa decisão e a versão do .NET escolhida, ambas decisões estruturais (mudam a estrutura de pastas do repositório e o manifesto de build).

## Decisão

1. **Um `.csproj` por módulo de negócio** (`Fecha11.Modules.<Módulo>`, para os 8 módulos de `ARCHITECTURE.md`), cada um contendo `Domain/`, `Application/`, `Infrastructure/`, `Presentation/` como **pastas internas**, não sub-projetos. Mais simples que granularizar por camada (evitaria 24+ projetos), e ainda permite impor "só contratos públicos" via `ProjectReference`: cada módulo referencia apenas `Fecha11.Shared`, nunca outro módulo; `Fecha11.Api` referencia todos os módulos e o `Shared`. A regra é verificável automaticamente mais tarde por NetArchTest (gate ainda não implementado, registrado em `QA.md`).
2. **`Fecha11.Api`** é o host fino (DI, middleware, Swagger/OpenAPI, `Program.cs`), sem regra de negócio, compondo os 8 módulos via método de extensão (`Add<Módulo>Module(this IServiceCollection)`) exposto por cada módulo em sua própria pasta `Presentation/`.
3. **`Fecha11.Shared`** concentra só contratos públicos entre módulos (interfaces, eventos de domínio, DTOs compartilhados) — nesta fatia está vazio, porque nenhum contrato real existe ainda (nenhuma entidade de domínio foi criada, fora de escopo da spec de fundação).
4. **Versão do .NET: 10 (LTS)**, fixada em `global.json` (`"version": "10.0.404"`, `"rollForward": "latestFeature"`), apesar de o ambiente ter o SDK 11.0.100 (STS) também instalado. .NET 10 tem 3 anos de suporte (LTS) contra 18 meses do .NET 11 (STS) — mais adequado a um back-end de produção de um projeto solo/bootstrapped, que não tem capacidade de acompanhar o ciclo mais curto de upgrades do STS. Pacotes EF Core/Npgsql foram fixados na versão `10.0.0` (a `11.0.0`, "latest" por padrão do `dotnet add package`, só suporta `net11.0` e não instala em um projeto `net10.0`).

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
|---|---|---|---|
| Um `.csproj` por módulo (escolhida) | Simples (1 projeto por módulo, não por camada); impõe a regra de dependência via `ProjectReference`; alinhada ao ADR 0003 | Um pouco mais de manifestos de build que uma solução única | — |
| Um `.csproj` por camada técnica (sugestão original da seção 9 da spec) | Mais simples à primeira vista | Contraria o ADR 0003 (organização vertical); misturaria Domain de todos os módulos num só assembly, dificultando isolar regra de negócio por módulo | Já descartada pelo plano antes desta fatia |
| Um único `.csproj` com todas as pastas | Menos manifestos ainda | Não impõe `ProjectReference` nenhuma — a regra de "só contratos públicos" dependeria 100% do NetArchTest, sem nenhuma barreira física | Reduz a defesa em profundidade da regra de dependência |
| .NET 11 (STS) | SDK mais novo já instalado, +1 versão de features | Suporte curto (18 meses); descontinuado antes de o produto validar tração | Produto bootstrapped não tem capacidade de upgrade forçado em 18 meses |

## Consequências

- **Positivas:** a regra "módulo só fala com módulo via contrato público" (ADR 0003) agora é impossível de violar sem erro de compilação (não há `ProjectReference` de módulo para módulo); `Fecha11.Api` fica mesmo fino, sem lógica de negócio; migração para .NET 11/12 fica documentada como decisão futura, não acidental.
- **Negativas:** qualquer necessidade real de comunicação entre módulos (ex.: `Reservations` perguntando a capacidade de `Matches`) vai exigir definir o contrato em `Fecha11.Shared` antes de implementar — mais disciplina de design, já prevista no ADR 0003.
- **Impacto em código, operação e time:** `global.json` fixa o SDK do repositório inteiro; `src/NuGet.Config` isola as origens de pacote deste repositório (ver nota abaixo); `src/Modules`, `src/Shared`, `src/Api` e `src/Tests` são as pastas-raiz de todo desenvolvimento de back-end seguinte.
- **Exceção registrada (Fatia 3):** endpoints transversais do host (ex.: health-check) e o `DbContext` compartilhado atual vivem em `Fecha11.Api`, não em um módulo, por serem infraestrutura do host, não regra de negócio de um módulo específico (detalhe em `.docs/ARCHITECTURE.md`). Fica em aberto, para quando os módulos precisarem de persistência própria, se cada um terá `DbContext` próprio ou se continuarão compartilhando o do host — não decidido agora.

## Nota operacional (não é decisão arquitetural, registrada aqui por transparência)

O ambiente de desenvolvimento tinha uma origem NuGet global (um feed privado configurado globalmente na máquina, não relacionado a este projeto) retornando `401 Unauthorized`, o que bloqueava qualquer `dotnet add package`/`dotnet restore` nesta solução. Foi criado `src/NuGet.Config` com `<clear />` + `nuget.org`, que isola as origens de pacote só dentro de `/src`, sem alterar o `NuGet.Config` global da máquina (usado por outros repositórios). Se esse feed privado precisar ser usado por este projeto no futuro, adicione-o explicitamente a `src/NuGet.Config`.
