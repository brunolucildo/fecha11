---
name: implement-me
description: Executes a spec end-to-end by loading project context, validating gaps with feature-concept, generating a plan, implementing it in vertical slices, running QA, and reporting. Use this skill whenever the user says "implement-me", "executa a spec", "implementa a spec", "rodar a spec", "aplicar o plano", "implement this spec", "build this feature from the spec", or passes a spec/plan name and expects the feature to be built—even if they do not mention the skill by name. Do not use it for planning only; use feature-concept for that.
---

# Implement Me

Executar uma spec de ponta a ponta: **contexto → validação → plano → implementação → QA → ADR → commit e push → relatório**.

Esta skill é a ponte entre uma spec escrita e código funcionando. Ela não substitui o julgamento: se a spec estiver incompleta, pare e complete antes de codar.

## Contrato da skill

- **Entrada:** nome da spec, caminho de arquivo ou plano existente.
- **Saída:** código implementado, plano atualizado, ADR (quando aplicável), commit e push feitos pela skill `commit-and-push` e relatório final no formato de `.docs/RULES.md`.
- **Não faz:** inventar requisitos, pular QA, declarar testes que não executou, expandir escopo sem confirmação, implementar algo que não esteja no plano ou seguir adiante com uma pendência bloqueante.

## Política de execução

Valores aprovados pelo responsável do projeto (ver `.docs/RULES.md`, seções 2, 8 e 10):

| Item | Valor |
| --- | --- |
| Papéis por modelo | Advisor: Opus; Dev: Sonnet; Tester: Haiku |
| Iteração contínua | não |
| Testes E2E | Playwright (regra fixa), salvo a exceção que o responsável tiver registrado em `.docs/RULES.md` §2, regra 4 |
| Pendência bloqueante | parar sempre e perguntar (inclui os itens extras definidos pelo responsável em `.docs/RULES.md` §8, que prevalecem) |
| Atribuição de IA em commit e PR | proibida |

### Papéis por modelo

Se o valor da tabela for "não usar", ignore esta subseção e trabalhe como agente único. Caso contrário, lance cada papel como subagent, escolhendo o modelo pelo parâmetro de modelo da ferramenta de subagent (`Agent`/`Task`): cada papel com o modelo que o valor aprovado na tabela indicar (ex.: `Advisor: Opus; Dev: Sonnet; Tester: Haiku`). Se a ferramenta não permitir escolher o modelo (ou o modelo pedido não estiver disponível), pare **antes de lançar o primeiro subagent**, diga isso ao responsável e pergunte como seguir; não finja o papel. Lance cada papel como subagent **novo** (um `fork` herda o modelo da sessão e ignora o parâmetro de modelo), com briefing autocontido (spec, plano, fatia, critérios de aceite, comandos reais); para o Advisor, prefira um tipo de agente **sem ferramentas de edição**, e o Tester só altera arquivos de teste.

- **Advisor:** valida o plano antes da implementação (§4), resolve dúvidas técnicas que o Dev levantar, decide se uma dúvida é pendência bloqueante e faz a revisão final do diff contra a spec e o plano (§6). **Não edita código** e não rebaixa o que cair em `.docs/RULES.md` §8 (nem nos extras do responsável).
- **Dev:** implementa uma fatia por vez, conforme o plano, e corrige as falhas devolvidas pelo Tester.
- **Tester:** escreve e roda os testes da fatia (unitários, de integração e E2E com Playwright, ou com a ferramenta da exceção registrada em `RULES.md` §2, regra 4) e, ao fim, os gates de `.docs/QA.md`. Devolve um relatório de falhas **com a saída real** e **não altera código de produção**; só arquivos de teste.

Ciclo por fatia: Dev implementa → Tester testa → em caso de falha, o relatório volta ao Dev → repete até ficar verde. **No máximo 3 ciclos de correção por fatia** (um ciclo = o Dev corrige e o Tester reroda os testes da fatia). Esgotados, consulte o Advisor uma vez e permita **no máximo 1 ciclo extra** aplicando a orientação dele; se a fatia continuar falhando, é pendência bloqueante (§10). **O Dev não altera testes para fazê-los passar**: só o Tester altera um teste, e justificando (teste errado versus código errado). A sessão principal não codifica nesse modo: ela lança os subagents, confere a evidência (lê a saída real dos testes) e atualiza o plano.

### Iteração contínua

- **`não`:** ao fim de **cada fatia**, pare, informe a evidência (testes, arquivos) e pergunte se segue para a próxima.
- **`até o PR da spec`:** o ciclo implementar → testar → corrigir repete sozinho, fatia a fatia, sem pedir confirmação entre elas, até os gates passarem, o commit/push ser feito e o **PR da spec ser aberto** (§8b). Pare aí e informe; não faça merge.
- **`sequência do mapa`:** como o anterior, mas ao abrir o PR de uma spec a execução segue, em ordem, para a próxima spec do mapa de `.plans/<epic>-breakdown.md`, cada uma em branch própria partindo da branch da spec anterior (PRs encadeados, cada PR citando a dependência). Se uma spec anterior exigir mudanças depois de aberta, ou o próximo item do mapa depender de decisão, pare e pergunte.

Em qualquer valor, a iteração contínua **nunca** passa por cima de pendência bloqueante, de gate obrigatório falhando ou de decisão irreversível (§10).

## 1. Resolver a spec

Aceite qualquer uma destas formas:

```text
implement-me user-registration
implement-me ./.specs/user-registration.md
implement-me ./.plans/user-registration-plan.md
```

Ordem de resolução para um slug `X`:

1. Caminho exato, se a entrada parecer um arquivo.
2. `.specs/X.md`
3. `.specs/X-spec.md`
4. `.plans/X-plan.md`
5. `.plans/X.md`
6. Busca por `**/X*.md`, ignorando dependências instaladas e artefatos de build.

Se houver mais de um candidato plausível, mostre os caminhos e peça para escolher. Se não houver nenhum, peça a spec ou use `create-spec` (spec nova) / `feature-concept` (spec + plano) para criá-la.

Quando a spec usar `.specs/_template.md`, verifique se todas as seções estão preenchidas: Escopo, Contexto, Necessidade de negócio, Requisitos, Fluxos e estados, Acceptance Criteria, O que fazer, O que não fazer, Riscos e dependências, Resultado, Perguntas abertas e premissas. Seção `TODO` é lacuna, não requisito. Se houver lacuna estrutural, rode `refine-spec` antes de implementar.

## 2. Carregar contexto (obrigatório)

Leia primeiro, nesta ordem, o que existir:

1. `AGENTS.md` da raiz — comandos reais, regras não negociáveis e mapa dos documentos.
2. `.docs/BUSINESS.md` — domínio, vocabulário e escopo.
3. `.docs/ARCHITECTURE.md` — limites, stack, estado atual vs. alvo e dívidas.
4. `.docs/DEVELOPMENT.md` — princípios, camadas e padrões.
5. `.docs/QA.md` — gates reais, baseline e checklist.
6. `.docs/RULES.md` — fluxo, templates de plano/ADR/relatório.
7. Os documentos de `AGENTS.md` pertinentes à spec (ex.: `DESIGN.md`/`DESIGN_SYSTEM.md` para UI, `SECURITY.md`, `DATA.md`, `API.md`, `OBSERVABILITY.md`, `TESTING.md`).
8. A spec/plano alvo.
9. `.adrs/` relevantes.
10. Código, configs e manifestos das áreas afetadas.

**Regra de precedência:** código executável > `.docs` > `README.md` da raiz. Se a spec contradizer o código ou a arquitetura, pare e mostre o conflito.

Antes de qualquer edição, produza um **contexto de execução** curto:

```markdown
## Contexto de execução

- Spec: <caminho>
- Objetivo: ...
- Restrições: ...
- Baseline conhecido: gates de QA (ver `.docs/QA.md`)
- Áreas afetadas: ...
- Riscos: ...
```

## 3. Validar a spec com feature-concept

Leia a spec e monte uma lista de lacunas:

- Requisito sem critério de aceite.
- Fluxo sem estado vazio/erro/carregando.
- Permissão ou isolamento não definido.
- Dado sensível sem retenção/isolamento.
- Integração sem timeout/retry/falha.
- Não-objetivo ausente.
- Decisão arquitetural sem alternativa considerada.
- Critério de pronto impossível de verificar.

**Se houver lacuna bloqueante**, carregue a skill `feature-concept` e faça apenas as perguntas necessárias para fechar a lacuna. Não repita o interrogatório inteiro; a spec já existe.

**Se a spec estiver completa**, não faça perguntas de processo. Siga para o plano.

Atualize a spec/plano com as respostas. Defaults só viram premissa depois da confirmação.

**Lacuna bloqueante = parada obrigatória.** Se a lacuna estiver marcada como bloqueante, for irreversível (autenticação, dinheiro, permissões, ou dados de forma destrutiva, com backfill ou com impacto em retenção/dados pessoais) ou cair em qualquer caso de `.docs/RULES.md` §8 (inclusive os extras definidos pelo responsável), **pare todo o desenvolvimento e pergunte**, mesmo na iteração contínua e mesmo que a pessoa pareça ausente: não escolha default nem siga com "premissa". Só uma lacuna **reversível e não bloqueante** pode seguir com o default mais conservador, registrado como **premissa não confirmada** no plano.

## 4. Gerar o plano

Crie ou atualize `.plans/<slug>-plan.md` usando o template de `.docs/RULES.md`. A spec correspondente fica em `.specs/<slug>.md`.

O plano precisa conter:

- Contexto, objetivo e não-objetivos.
- Requisitos com IDs e critérios de aceite.
- Fluxos e estados.
- Dados, permissões e integrações.
- Decisões, premissas e dúvidas.
- Fatias verticais de implementação (não camadas horizontais), na tabela "Fatias de implementação" do modelo, cada uma com requisitos, testes (incluindo E2E, com Playwright salvo exceção registrada, quando houver fluxo de usuário) e status.
- Arquivos/áreas afetadas.
- Estratégia de testes por fatia.
- Riscos, rollback e critério de pronto.

Se já existir um plano, **reconcilie** em vez de sobrescrever: preserve decisões anteriores, marque o que mudou e registre o motivo.

Apresente um resumo de 5–10 linhas. Prossiga para a implementação, salvo se houver:

- decisão de alto impacto ou irreversível;
- dependência nova relevante;
- mudança destrutiva;
- conflito entre spec e documentação;
- lacuna bloqueante sem resposta.

Nesses casos, peça confirmação explícita. Com o Advisor habilitado, ele valida o plano antes de o status passar a `pronto para implementar`.

**O plano é o contrato.** Só se implementa o que está na tabela de fatias, na ordem dela. O status do plano acompanha o trabalho: `pronto para implementar` → `em implementação` → `concluído`. Se a realidade exigir um desvio (fatia nova, requisito que muda, arquivo fora do previsto), **atualize o plano com o motivo antes de codar**; se o desvio for decisão de escopo, é pergunta ao responsável. Uma **mudança de esquema, migration ou contrato** não prevista no plano é um desvio: atualize o plano, registre o ADR (§7) e, se for destrutiva, tiver backfill ou tocar retenção/dados pessoais, trate como pendência bloqueante. Se a mudança cair em qualquer item de `.docs/RULES.md` §8 (inclusive os extras do responsável), ela é bloqueante **antes** de qualquer edição: pare, pergunte, e só depois da resposta atualize o plano e registre o ADR.

**Plano (`pronto para implementar`) ou spec (`pronta`) com pergunta bloqueante em aberto:** rebaixe-o para `rascunho`, registre a pergunta e pare (§10). Um plano reconciliado, ou já `em implementação`, exige nova validação do Advisor, se habilitado, antes de seguir. Antes da primeira fatia confira também que `origin` existe e casa com a política de Git; se não casar, avise já, em vez de descobrir só no fim. Antes da primeira fatia, confirme que não está na branch padrão; se estiver, crie `<type>/<slug-da-spec>` (mantendo o prefixo numérico da spec), conforme a política de Git de `commit-and-push`. Na iteração `sequência do mapa`, a branch da spec seguinte é criada **a partir da branch da spec anterior** (PRs encadeados), mesmo que você não esteja na branch padrão; se o PR da anterior já tiver sido mesclado, parta da branch padrão atualizada e avise (confira o merge pela ferramenta de PR ou com `git fetch`; atualize a padrão com `git switch <padrão>` e `git pull --ff-only`; o PR da spec nova terá a padrão como base). Nunca commite na branch de outra spec.

## 5. Implementar em fatias verticais

As fatias vêm do plano, **na ordem**. Uma fatia por vez: **requisito → código → teste → verificação**. Evite escrever todo o código e só depois testar. Ao concluir cada fatia, marque-a como `concluída` no plano, com a evidência (comando e resultado) e, se algo desviou, o motivo.

**Testes E2E: sempre com Playwright** (use a skill `playwright`, se estiver instalada; senão, siga `.docs/TESTING.md`). **Preferência por outra ferramenta** (velocidade, familiaridade) **não é motivo**: mantenha o Playwright e registre a proposta. Se o tipo de projeto não for atendido por ele ou o projeto já usar outra ferramenta de E2E, é pendência bloqueante: pare e pergunte em vez de trocar ou misturar.

Antes de cada fatia, carregue as skills especializadas aplicáveis **listadas em `AGENTS.md` (seção de skills)** e em `.docs/RULES.md` §9. Se uma skill listada não estiver instalada, siga os documentos do projeto e registre a ausência no relatório. Não invente comandos nem APIs.

Regras de execução:

- Respeite os limites de `.docs/ARCHITECTURE.md` (quem pode importar quem; onde mora cada tipo de código).
- Siga `.docs/DEVELOPMENT.md` e, em qualquer UI, `.docs/DESIGN.md`/`DESIGN_SYSTEM.md` quando existirem.
- Faça a menor mudança que atende ao requisito; não refatore fora do escopo.
- Não adicione dependência sem justificar problema, alternativa e custo.
- Não edite artefatos gerados nem lockfiles manualmente.
- Não commite segredo, dado pessoal ou dado real.
- Atualize `.docs` na mesma mudança se a realidade divergir.
- Após cada fatia, rode a verificação mais barata que prove o comportamento (teste focado, checagem de tipos do módulo, lint do arquivo), usando os comandos reais de `AGENTS.md`/`QA.md`.

## 6. Validar

Execute os **gates reais de `.docs/QA.md`, na ordem em que o documento os lista**. Os comandos vêm de lá, não desta skill. Com o Advisor habilitado, depois de os gates passarem e **antes do commit (§8)**, ele revisa o diff contra a spec e o plano e aponta o que falta ou sobra; correções voltam ao Dev (e aos gates) antes de seguir.

Observações:

- **Nunca** afirme que um comando passou sem ter executado.
- Se um gate listado ainda não existe no projeto (marcado como A DEFINIR em `QA.md`), pare e avise: não o invente nem o declare passado.
- Falhas pré-existentes registradas no baseline de `QA.md` não são atribuídas à sua mudança e não são mascaradas.
- Testes só entram no relatório se existir runner configurado e você os tiver executado.
- Para UI, faça a verificação manual do checklist de `QA.md` e rode os E2E dos fluxos da spec (Playwright, salvo exceção registrada).
- Se a mudança for só de documentação, o build pode ser dispensado com justificativa; lint e tipos continuam desejáveis.

Se um gate falhar:

1. Leia a causa.
2. Corrija.
3. Rode novamente.
4. Se for pré-existente e fora do escopo, registre com evidência e siga.

## 7. Registrar ADR

Crie `.adrs/NNNN-titulo.md` quando a implementação:

- muda estrutura de pastas ou contrato entre partes;
- adiciona dependência relevante;
- escolhe tecnologia ou padrão;
- altera modelo de dados, autenticação ou multi-tenancy;
- define estratégia de testes, observabilidade ou deploy.

Use o template de `.docs/RULES.md`. Numere sequencialmente e atualize o índice, se existir. O ADR nasce como `proposto`; só passa a `aceito` com a decisão explícita da pessoa responsável.

## 8. Commit e push

**Último passo de toda execução de spec.** Depois de implementar, validar e registrar o ADR, chame a skill `commit-and-push` (pela ferramenta `Skill`, passando o slug da spec como contexto) para commitar todas as mudanças com uma mensagem Conventional Commits e fazer o push.

Antes de chamar:

1. Atualize o status da spec e do plano (ex.: `concluída`, ou `em implementação` com a pendência declarada) e o histórico de refinamento.
2. Confirme que os gates da seção 6 foram executados e passaram. **Não commite com gate obrigatório falhando**: pare, explique e peça decisão. Falhas pré-existentes e fora do escopo, já registradas com evidência, não bloqueiam.
3. Garanta que nenhum segredo, arquivo de ambiente real ou artefato gerado está entre as mudanças.

Se `commit-and-push` parar (sem repositório git, push impossível por falta de remoto, conflito, push rejeitado, arquivo suspeito), **não contorne**: registre o motivo no relatório final como pendência e informe o próximo passo ao usuário. A iteração contínua também para: não siga para a próxima fatia, o PR ou a próxima spec.

## 8b. Pull request

- **Iteração contínua `até o PR da spec` ou `sequência do mapa`:** depois do push, abra o PR com a ferramenta de PR do projeto (a da política de Git de `commit-and-push`): base na branch padrão (ou na branch da spec anterior, na sequência do mapa), título igual ao header do commit da entrega da spec (o principal, se houver mais de um) e corpo com resumo, link da spec e do plano, tabela de gates com a saída real e o que não rodou. **Não inclua atribuição de IA** no título nem no corpo. **Nunca faça merge.** Se a ferramenta de PR não existir ou não estiver autenticada, deixe o corpo pronto em arquivo e registre o passo manual.
- **Iteração contínua `não`:** não abra o PR; registre-o como pendente no relatório, com o passo manual, e pergunte se a pessoa quer que você o abra.
- **Commit parcial a pedido** (no meio da spec, ex.: "commita só a F1 e sobe"): é permitido. Rode antes os gates aplicáveis (lint e tipos sempre; os testes das fatias concluídas) (com a revisão do Advisor, se habilitado), deixe o plano em `em implementação` e registre o PR como pendente (só abra a pedido).

## 9. Relatório final

Siga `.docs/RULES.md` seção 6, nesta ordem:

1. **Decisões arquiteturais** — resumo e link do ADR.
2. **QA manual** — passos reproduzíveis.
3. **Arquivos modificados** — caminhos.
4. **Bibliotecas instaladas** — nome, versão, workspace e motivo; "nenhuma" se for o caso.
5. **Racionais** — por que a solução é correta e o que foi descartado.
6. **Comandos executados** — comando e resultado real; declare o que não rodou (inclua o commit e o push).

Inclua também:

- Commit e push: branch, hash curto, header da mensagem e resultado do push (ou o motivo de não ter ocorrido). PR: se a iteração contínua for `até o PR da spec` ou `sequência do mapa`, ele foi aberto em §8b e consta aqui com a URL; com iteração `não`, ou sem ferramenta de PR, registre o PR como **pendente** e o passo manual.
- Requisitos da spec atendidos (R1, R2...).
- O que ficou fora ou pendente.
- Riscos residuais e próximo passo.

## 10. Pendência bloqueante: parar e perguntar

Pendência bloqueante é a definida em `.docs/RULES.md` §8; **a lista abaixo e a de §8 valem juntas**, e os itens extras do responsável em §8 prevalecem. Também é bloqueante: duas interpretações do requisito com impactos diferentes, decisão de produto (preço, permissão, retenção, multi-tenancy) e conflito com `.docs/BUSINESS.md` ou `ARCHITECTURE.md`. Diante de uma, **pare todo o desenvolvimento** (inclusive subagents e a iteração contínua), registre-a no plano, explique o bloqueio, apresente opções, recomende uma e espere a resposta explícita. São casos obrigatórios:

- a spec não existe ou está ambígua em ponto bloqueante;
- a mudança é destrutiva ou irreversível;
- falta credencial, serviço externo ou dado;
- a solução exige dependência pesada ou troca de tecnologia;
- o comportamento esperado conflita com `.docs/BUSINESS.md` ou `.docs/ARCHITECTURE.md`;
- o baseline está quebrado de forma que impede validar a mudança;
- uma fatia continua falhando depois de 3 ciclos de correção (e da consulta ao Advisor, se habilitado);
- a spec, o plano ou os documentos têm pergunta ou A DEFINIR marcado como bloqueante e sem resposta;
- o E2E exigiria outra ferramenta que não o Playwright (salvo a exceção registrada pelo responsável, se houver).

Ao parar, explique o bloqueio, apresente opções e recomende uma.

## Guardrails

- Não implemente além da spec nem fora do plano; melhorias viram sugestão e desvios atualizam o plano antes do código.
- Não siga com pendência bloqueante em aberto, nem na iteração contínua.
- Não escreva atribuição de IA ("Feito pelo Claude", "Generated with ...", "Co-Authored-By" de IA) em commits nem em PRs.
- Não faça merge de PR.
- Não faça "teste de fumaça" mental e chame de QA.
- Não use supressão de erro de tipo ou de lint (ex.: `any`, `@ts-ignore`, `eslint-disable` e equivalentes da linguagem) para fazer o gate passar.
- Não deixe log de depuração, placeholder ou código morto.
- Respeite blocos de `AGENTS.md` mantidos por ferramentas (delimitados por `BEGIN:`/`END:`): não os edite nem os remova.
- Não encerre a execução da spec sem rodar `commit-and-push`, nem commite com gate obrigatório falhando.
- Se a spec pedir algo que a arquitetura proíbe, a arquitetura vence até decisão explícita em contrário.
