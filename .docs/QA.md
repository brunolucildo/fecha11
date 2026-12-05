# QA — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (gates-alvo); o CI real, quando existir, é a fonte de verdade de execução.
> **Status:** alvo (projeto novo: nada implementado — nenhum gate abaixo é executável ainda)
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04

## Estado atual do baseline

Projeto do zero: não há baseline medido. `QUALITY.md` só será criado quando houver a primeira medição real (ver `docs-catalog`, regra do catálogo).

## Pré-requisitos

⚠ A DEFINIR: comandos reais de instalação (`npm install`, `dotnet restore` etc.) e de subida do ambiente local — impacto: nenhum agora, serão confirmados quando a spec de fundação criar o projeto — dono: Bruno/implement-me, na primeira spec.

## Gates obrigatórios (alvo — ordem em que devem rodar)

Tipos de gate **aceitos** pelo responsável (rodada de qualidade/operação e de arquitetura, 2026-12-04). O comando exato de cada um é A DEFINIR até o projeto existir — quando um comando não existir, ele **não entra como gate real**, fica registrado como "criar o script `<x>`".

| # | Gate | O que prova | Comando | Status |
|---|---|---|---|---|
| 1 | Lint (front) | Código JS/TS segue as regras ESLint/Prettier | ⚠ A DEFINIR: `npm run lint` | Alvo |
| 2 | Analisadores (back) | Código C# segue os analisadores padrão do .NET | ⚠ A DEFINIR: `dotnet format --verify-no-changes` | Alvo |
| 3 | Build (front) | Front-end compila sem erro | ⚠ A DEFINIR: `npm run build` | Alvo |
| 4 | Build (back) | Back-end compila sem erro | ⚠ A DEFINIR: `dotnet build` | Alvo |
| 5 | Testes unitários/integração (back) | Regras de negócio críticas (reservas, capacidade, waitlist, aprovação) estão corretas | ⚠ A DEFINIR: `dotnet test` | Alvo |
| 6 | Testes unitários (front) | Componentes e lógica de UI estão corretos | ⚠ A DEFINIR: `npm run test` (Vitest) | Alvo |
| 7 | Verificação de arquitetura | Nenhum módulo acessa `DbContext`/entidade interna de outro módulo (regra de `ARCHITECTURE.md`) | ⚠ A DEFINIR: comando do NetArchTest, roda junto com os testes de back-end | Alvo |
| 8 | E2E (Playwright) | Jornadas críticas (cadastro → login → descoberta → reserva → aprovação) funcionam de ponta a ponta | ⚠ A DEFINIR: `npx playwright test` | Alvo |

Todo PR roda os gates 1–7 antes de poder ser mesclado; o gate 8 (Playwright) roda nas jornadas críticas antes do deploy em produção (decidido, rodada de qualidade/operação).

## Como subir o ambiente

⚠ A DEFINIR por completo — depende da spec de fundação do projeto (variáveis de ambiente, banco local vs. Supabase de desenvolvimento, etc.). Será preenchido quando essa spec existir.

## Checklist manual

Adaptado ao tipo de projeto (app web responsivo + PWA — todos os itens abaixo se aplicam):

- [ ] Responsividade: layout funciona em largura de celular (~400px) até desktop.
- [ ] Navegação por teclado: foco visível, ordem de tabulação lógica, nenhuma ação só por mouse.
- [ ] Estados: vazio, carregando, erro e sucesso estão cobertos nas telas principais (descoberta, detalhes da partida, minhas partidas).
- [ ] Console do navegador sem erro/warning não tratado.
- [ ] Tema claro e tema escuro, ambos legíveis e com contraste adequado (WCAG AA).
- [ ] PWA: manifest válido, instalável, ícones corretos.

## Dívidas de QA conhecidas

- Nenhuma — projeto do zero, nada implementado ainda.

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
| Comandos exatos de cada gate | A DEFINIR | Dependem do projeto existir | Nenhum agora; resolvido na spec de fundação | Bruno / implement-me |
| Como subir o ambiente local | A DEFINIR | Dependem da spec de fundação | Nenhum agora | Bruno / implement-me |
