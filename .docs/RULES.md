# Regras de trabalho

> **Público:** agentes de código e pessoas que vão executar tarefas em Fecha11.
> **Fonte de verdade:** este arquivo; em caso de conflito, siga a ordem de precedência da seção 1. Estas regras são obrigatórias.
> **Status:** em uso — fluxo Spec Driven exercitado nas specs `0001`–`0039`
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 · sincronização de status em 2026-12-18 (specs 0001–0039), ainda sem revisão formal de Bruno

## 1. Precedência de informação

1. **Código executável:** manifestos, configs de build/CI e o que realmente roda.
2. **`.docs/`:** contexto, intenção e convenções do projeto.
3. **`README.md` da raiz:** resumo de entrada; **não** é fonte de verdade.

Se o código divergir da documentação, o código vence. Atualize `.docs/` na mesma mudança; não deixe a divergência para depois.

## 2. Fluxo obrigatório

Toda tarefa de desenvolvimento segue esta ordem:

1. **Entender:** leia os documentos relevantes (`AGENTS.md` → `BUSINESS.md`/`ARCHITECTURE.md` → `DEVELOPMENT.md`/`QA.md`).
2. **Especificar:** use `breakdown-specs` quando o pedido juntar várias capacidades (ela quebra em várias specs e chama `create-spec` para cada uma); use `create-spec` para transformar um pedido de uma só capacidade em `.specs/<slug>.md`; use `refine-spec` para auditar uma spec existente; use `feature-concept` quando também for necessário planejar.
3. **Planejar (obrigatório):** todo desenvolvimento tem um plano em `.plans/<slug>-plan.md`, gerado a partir da spec (por `feature-concept` ou pelo próprio `implement-me`). **Sem plano com status `pronto para implementar`, não há código.**
4. **Implementar seguindo o plano:** `implement-me <slug>` executa as **fatias do plano, na ordem**, e marca cada uma como concluída no plano. Nada fora das fatias é implementado; se a realidade exigir um desvio, atualize o plano (com o motivo) **antes** de codar.
5. **Validar:** execute os gates de `QA.md` e a verificação manual aplicável.
6. **Registrar ADR:** crie `.adrs/NNNN-titulo.md` para decisões estruturais.
7. **Commit e push:** ao final de cada spec, execute a skill `commit-and-push` (ver seção 7), só com os gates obrigatórios passando.
8. **Pull request:** com iteração contínua habilitada (seção 10), `implement-me` abre o PR da spec (nunca faz merge); sem ela, o PR fica pendente e é aberto só a pedido.
9. **Reportar:** entregue o relatório final da seção 6, incluindo branch, hash, resultado do push e o PR (aberto ou pendente).

Tarefas triviais (typo, formatação, ajuste de texto) podem usar um plano de 3 linhas, mas **não pulam** o registro. Se a spec já existir e estiver completa, `implement-me` pode ser usada diretamente, sem repetir o interrogatório.

### Regras fixas do fluxo

Valem para qualquer pessoa ou agente, e não dependem de configuração:

1. **O plano manda.** O desenvolvimento segue o plano; o plano é atualizado antes de qualquer desvio.
2. **Pendência bloqueante para tudo.** Ao achar uma pendência bloqueante (definição na seção 8), pare **todo** o desenvolvimento, pergunte e só retome com resposta explícita. Isso vale mesmo na iteração contínua (seção 10).
3. **Sem atribuição de IA em commits e PRs.** Mensagens de commit e descrições de PR não trazem "Feito pelo Claude", "Generated with ...", "Co-Authored-By: ..." de IA nem qualquer linha equivalente.
4. **Testes E2E sempre com Playwright.** Se o tipo de projeto não for atendido por ele (ex.: CLI, aplicativo nativo) ou já existir outra ferramenta de E2E, pare e pergunte; não troque nem misture por conta própria; preferência por outra ferramenta (velocidade, familiaridade) não é motivo.

## 3. Antes de planejar

Se o pedido tiver mais de uma capacidade, use `breakdown-specs` para cortá-lo em specs pequenas (uma capacidade por spec, em ordem de dependência). Use `create-spec` para escrever a spec a partir de um prompt, `refine-spec` para corrigir uma spec existente e `feature-concept` quando a ideia estiver vaga e for necessário um interrogatório profundo seguido de plano.

A spec segue `.specs/_template.md`. Ela só está pronta quando:

- o escopo dentro/fora está fechado;
- todo requisito `Must` tem critério de aceite verificável;
- fluxos e estados (vazio, carregando, erro) estão descritos;
- permissões, dados sensíveis e integrações têm regras e caminhos de falha;
- perguntas abertas estão marcadas como bloqueantes ou não.

Se as skills não estiverem disponíveis, responda explicitamente a estas perguntas no plano:

1. Qual problema do usuário/negócio esta tarefa resolve?
2. Qual é o comportamento esperado, em passos observáveis?
3. O que está **fora** do escopo?
4. Quais dados entram e saem? Quem pode acessá-los?
5. Quais erros e estados vazios precisam existir?
6. Como saberemos que ficou pronto? Quais testes provam isso?
7. Que decisão arquitetural isso força? Há alternativa mais simples?

Se alguma resposta crítica estiver ambígua, **pare e pergunte** antes de implementar. Só uma premissa **reversível e não bloqueante** pode seguir com o default mais conservador, registrada no plano como premissa não confirmada.

## 4. Template de plano

Arquivo: `.plans/<slug>-plan.md`. A spec correspondente fica em `.specs/<slug>.md`.

```markdown
# Plano — <título>

- **Status:** rascunho | pronto para implementar | em implementação | concluído
- **Slug:** <slug>
- **Spec:** `.specs/<slug>.md`
- **Data:** aaaa-mm-dd

## Contexto

Problema, usuário afetado e estado atual.

## Objetivo

Resultado observável esperado.

## Não-objetivos

O que não será feito nesta tarefa.

## Usuários e permissões

Papéis, isolamento e regras de acesso.

## Fluxos e estados

Caminho feliz, vazio, carregando, erro, cancelamento e retry.

## Requisitos

| ID  | Requisito | Prioridade (Must/Should/Could/Won't) | Critério de aceite       |
| --- | --------- | ------------------------------------ | ------------------------ |
| R1  | ...       | Must                                 | Given... When... Then... |

## Contratos de dados

Entidades, campos, fonte de verdade, retenção e PII.

## Integrações

Sistemas, autenticação, timeout, retry, idempotência e caminho de falha.

## Decisões e premissas

- Decisão:
- Premissa:
- Dúvida em aberto:

## Abordagem

1. Passo
2. Passo

## Fatias de implementação

Cada fatia é vertical (requisito → código → teste → verificação) e é a unidade que `implement-me` executa e marca.

| #   | Fatia | Requisitos | Testes (incluindo E2E, quando houver fluxo; Playwright, salvo exceção da seção 2, regra 4) | Status (pendente / em andamento / concluída / bloqueada) |
| --- | ----- | ---------- | ------------------------------------------------------------------------------------------ | -------------------------------------------------------- |
| 1   | ...   | R1         | ...                                                                                        | pendente                                                 |

## Arquivos previstos

- `caminho` — motivo

## Testes

- Unitário:
- Integração:
- E2E:
- Manual:

## Riscos e rollback

- Risco:
- Como reverter:

## Critério de pronto

- [ ] ...

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
| -------- | ------- | ----------- | ----------- |
```

Regras de qualidade:

- Todo item `Must` tem critério de aceite verificável.
- Toda integração tem caminho de falha.
- Todo dado sensível tem regra de acesso e retenção.
- Toda premissa tem impacto declarado.
- Nenhuma pergunta aberta pode bloquear a implementação sem estar marcada como bloqueante.
- Nada de "implementar a feature" como passo; os passos precisam ser ações concretas.

## 5. Template de ADR

Arquivo: `.adrs/NNNN-titulo.md` (numeração sequencial, `kebab-case`).

```markdown
# NNNN — <título>

- **Status:** proposto | aceito | aceito (retroativo) | substituído por NNNN
- **Data:** aaaa-mm-dd

## Contexto

Situação, forças e restrições que exigem uma decisão.

## Decisão

O que foi decidido, em uma frase clara.

## Alternativas consideradas

| Alternativa | Prós | Contras | Por que não |
| ----------- | ---- | ------- | ----------- |

## Consequências

- Positivas:
- Negativas:
- Impacto em código, operação e time:
```

Crie ADR quando a decisão: muda estrutura de pastas, adiciona dependência relevante, define contrato entre partes, escolhe tecnologia, altera modelo de dados, autenticação, multi-tenancy ou estratégia de testes/observabilidade. Um ADR só passa a `aceito` com a decisão explícita da pessoa responsável.

## 6. Relatório final

Ao final de cada tarefa de desenvolvimento, entregue **nesta ordem**:

1. **Decisões arquiteturais:** resumo das decisões e link para o ADR criado.
2. **QA manual:** passos para uma pessoa reproduzir a validação.
3. **Arquivos modificados:** lista de caminhos.
4. **Bibliotecas instaladas:** nome, versão, workspace e motivo. Se nenhuma, diga "nenhuma".
5. **Racionais:** por que a solução escolhida é a correta e o que foi descartado.
6. **Comandos executados:** copie os comandos e o resultado real. Se algo não foi executado, diga explicitamente.

```markdown
## Decisões

- ...

## QA manual

1. ...

## Arquivos modificados

- `...`

## Bibliotecas instaladas

Nenhuma. / `pacote@versao` em `workspace` — motivo.

## Racionais

...

## Comandos executados

| Comando          | Resultado                               |
| ---------------- | --------------------------------------- |
| `<comando real>` | Passou / Falhou / Não executado: motivo |
```

## 7. Limites de atuação

- **Escopo:** não refatore, renomeie ou reformate código fora da tarefa. Melhorias viram sugestão.
- **Dependências:** não adicione biblioteca sem justificar problema, alternativa e custo.
- **Segredos:** nunca commite `.env`, chave, token ou credencial. Não leia segredos sem necessidade.
- **Dados:** não use dado real de pessoas (usuários, clientes ou outros titulares de dados) em teste, exemplo ou log.
- **Destrutivo:** não apague arquivos, branches ou dados sem confirmação explícita.
- **Git:** commit e push só pela skill `commit-and-push`, a pedido do usuário ou no último passo de uma spec. **Sem atribuição de IA** em commits e PRs (seção 2, regra 3). Commits em Conventional Commits, descrição em inglês; push só para `https://github.com/brunolucildo/fecha11.git`; branch padrão `main` (commit raiz direto nela); **nome de branch sempre ligado ao assunto**, no formato `<tipo>/<assunto-em-kebab-case>` (`feat/NNNN-slug` para spec, `fix/`, `docs/`, `ci/`, `refactor/`, `test/`), nunca um nome genérico ou aleatório; **autor de todo commit: `brunolucildo`** (`git commit --author="Bruno Lucildo da Silva <49033432+brunolucildo@users.noreply.github.com>"`, o mesmo e-mail `noreply` do GitHub já presente no histórico), nunca a identidade do agente; PR obrigatório via `gh`, com auto-revisão (equipe pequena/solo); hooks de pre-commit (Husky+lint-staged no front, `dotnet format` no back) bloqueiam o commit em caso de falha — nunca pule com `--no-verify`.
- **Pendências:** ao encerrar qualquer entrega com pendências que dependam do Bruno (aceite de ADR, escolha de provedor, QA manual, abrir PR etc.), **sempre apresentar um quiz** (pergunta por pendência, com opção recomendada) em vez de só listá-las em texto; as respostas são registradas nos documentos afetados (regra do Bruno, 2026-12-12).
- **Gerados:** não edite artefatos gerados (build, cache, dependências instaladas) nem lockfiles manualmente.
- **Honestidade:** não invente saída de comando, teste, benchmark ou cobertura. Não declare algo pronto sem validar.

## 8. Pendência bloqueante: parar e perguntar

**Pendência bloqueante** é qualquer um destes casos:

- pergunta, premissa ou A DEFINIR marcado como bloqueante na spec, no plano ou nos documentos;
- o requisito admite duas interpretações com impactos diferentes;
- a mudança exige decisão de produto (preço, permissão, retenção, multi-tenancy) ou é irreversível/destrutiva;
- seria necessário adicionar dependência pesada ou trocar tecnologia (inclusive trocar a ferramenta de E2E, salvo a exceção registrada na seção 2, regra 4, se houver);
- há conflito entre documentos, ou entre documento e código;
- o baseline está quebrado de forma que impede validar a mudança;
- a spec ou o plano está ausente ou ambíguo em ponto bloqueante;
- a validação exigiria credencial, serviço externo ou dado que você não tem;
- uma fatia continua falhando depois do limite de tentativas da seção 10.

**Diante de uma pendência bloqueante é obrigatório parar todo o desenvolvimento**, inclusive subagents e a iteração contínua: registre no plano, explique o bloqueio, apresente opções, recomende uma e **espere a resposta explícita**. Não escolha um valor padrão para seguir.

## 9. Skills

| Contexto                        | Skill                                            |
| ------------------------------- | ------------------------------------------------ |
| Quebrar prompt grande em specs  | `breakdown-specs` (quando houver 2+ capacidades) |
| Criar spec a partir de prompt   | `create-spec`                                    |
| Refinar/auditar spec existente  | `refine-spec`                                    |
| Interrogatório profundo + plano | `feature-concept`                                |
| Executar uma spec               | `implement-me <slug>`                            |
| Commitar e subir ao fim da spec | `commit-and-push`                                |

As skills do projeto vivem em `.claude/skills/<nome>/SKILL.md`. Ao alterar uma skill, atualize esta tabela e o `AGENTS.md` na mesma mudança.

`refactor-slices` não foi instalada nesta fase (projeto do zero, sem código para auditar). Ver `AGENTS.md` para como instalá-la quando houver código e uma arquitetura-alvo exercitada.

Se uma skill de terceiros esperada não estiver instalada, **não invente** e **não bloqueie**: siga estes documentos, aplique o checklist equivalente e registre a ausência no relatório.

## 10. Execução assistida por IA

Política aprovada pelo responsável do projeto:

| Item              | Valor                                           |
| ----------------- | ----------------------------------------------- |
| Papéis por modelo | Advisor: Opus; Dev: Sonnet; Tester: Haiku       |
| Iteração contínua | não                                             |
| Testes E2E        | Playwright (regra fixa), sem exceção registrada |

- **Papéis por modelo:** o **Advisor** valida o plano, resolve dúvidas técnicas e revisa o resultado final contra a spec e o plano, sem editar código; o **Dev** implementa as fatias e corrige falhas; o **Tester** escreve e roda os testes (unitários, de integração e E2E com Playwright) e os gates, devolve falhas com evidência e **não altera código de produção**.
- **Iteração contínua:** desabilitada. O agente **para ao fim de cada fatia**, informa a evidência e pergunta se segue.
- **Limite de tentativas:** no máximo 3 ciclos de correção por fatia. Esgotado o limite, o Advisor é consultado uma vez e orienta **no máximo 1 ciclo extra**; se a fatia continuar falhando, é pendência bloqueante (seção 8). O Dev não altera testes para passar; só o Tester os altera, com justificativa.
- A iteração contínua **nunca** passa por cima de pendência bloqueante, de gate obrigatório falhando ou de decisão irreversível.

## Decisões e premissas

| Item                                             | Estado (decidido / sugestão aprovada / A DEFINIR) | Origem                                                    | Impacto                                                  | Dono (se pendente)          |
| ------------------------------------------------ | ------------------------------------------------- | --------------------------------------------------------- | -------------------------------------------------------- | --------------------------- |
| Política de Git (seção 7)                        | decidido                                          | R7 Rodada A, 2026-12-04                                   | Define como commit/push/PR funcionam em todo o projeto   | —                           |
| Papéis por modelo e iteração contínua (seção 10) | decidido                                          | R7 Rodada C, 2026-12-04                                   | Define como a execução assistida por IA opera            | —                           |
| refactor-slices não instalada                    | decidido                                          | G3, 2026-12-04 — projeto do zero, sem código para auditar | Sem gate automático de arquitetura até ela ser instalada | Bruno, quando houver código |
