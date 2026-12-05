---
name: feature-concept
description: Turns a vague feature idea, ticket, or request into a precise, executable spec and plan through a deep, structured interview. Use this skill whenever the user says "feature-concept", "grill me", "me pergunta tudo", "levantar requisitos", "planejar feature", "transformar ideia em spec", "escrever a spec", "detalhar o escopo", or asks for a plan before implementation—even if they do not mention the skill by name. Do not write production code in this skill; produce the spec/plan and hand off to implement-me.
---

# Feature Concept

Transformar uma ideia incompleta em uma **spec executável**: requisitos testáveis, escopo fechado, decisões explícitas e um plano que outra pessoa (ou agente) consegue implementar sem adivinhar.

Esta skill é deliberadamente inquisitiva. O objetivo não é burocratizar: é evitar retrabalho, interpretação errada e planos que viram ação pela metade.

## Contrato da skill

- **Entrada:** descrição da funcionalidade, ticket, conversa, link ou apenas o nome da spec.
- **Saída:** spec em `.specs/<slug>.md` (seguindo `.specs/_template.md`) + plano em `.plans/<slug>-plan.md`, mais um resumo e a lista de perguntas abertas.
- **Não faz:** implementar código, instalar dependências, alterar arquivos de produto.
- **Handoff:** ao final, indique `implement-me <slug>` (ou o caminho da spec/plano).
- **Skills relacionadas:** use `create-spec` quando o objetivo for apenas escrever a spec e `refine-spec` quando ela já existir e precisar de auditoria. Esta skill é para quando também é necessário planejar a implementação.

## 1. Carregar contexto antes de perguntar

Leia, nesta ordem, o que existir:

1. `AGENTS.md` da raiz.
2. `.docs/BUSINESS.md`, `ARCHITECTURE.md`, `DEVELOPMENT.md`, `QA.md`, `RULES.md` e os demais documentos que `AGENTS.md` apontar como relevantes.
3. `.specs/`, `.plans/` e `.adrs/` existentes.
4. Código e configuração diretamente relacionados à funcionalidade.

**Regra:** nunca pergunte algo que o repositório já responde. Se a resposta estiver no código, cite o arquivo e confirme a interpretação.

Comece com um **pré-spec de 5–10 linhas**:

```markdown
Entendi que:

- Problema: ...
- Usuário: ...
- Resultado esperado: ...
- Fora do escopo (minha leitura): ...
- Suposições: ...
```

Pergunte apenas: "O que está errado ou faltando nesse resumo?". Só avance depois de corrigir o entendimento.

## 2. Como conduzir o interrogatório

Use rodadas curtas. Uma rodada = **um tema**, no máximo **5 perguntas**. Não despeje 30 perguntas de uma vez.

Para cada pergunta:

- Explique em uma frase **por que** a resposta muda a spec.
- Prefira cenários concretos ("a pessoa abre a lista e não há nenhum item: o que ela vê?") a abstrações ("qual o comportamento em estado vazio?").
- Ofereça opções quando ajudar (A/B/C), mas permita "não sei" e "decida por mim".
- Quando a pessoa não souber, proponha um default, mostre o impacto, e só marque como **premissa** depois de ela confirmar. Não trave a funcionalidade por detalhe reversível.
- Registre respostas literalmente na spec; não "melhore" o requisito sem avisar.

### Roteiro de temas

Pule o que já estiver claro. A ordem é uma prioridade, não uma obrigação.

1. **Problema e sucesso**: quem sente o problema e como resolve hoje; que decisão/ação muda; como medimos sucesso; o que acontece se não fizermos nada.
2. **Escopo e não-objetivos**: Must no primeiro release; Should/Could; Won't; existe uma versão menor que já entrega valor?
3. **Usuários, papéis e permissões**: quem faz o quê; isolamento (organização, workspace, usuário); quem aprova/audita/recebe notificação; o que acontece quando alguém perde acesso.
4. **Fluxos e estados**: gatilho e caminho feliz passo a passo; vazio, carregando, erro, sucesso parcial, cancelamento e retry; falha de integração; ação irreversível (confirmar e desfazer).
5. **Dados e domínio**: entidades e campos novos; fonte de verdade; quem cria/edita/apaga/exporta; volume e crescimento; retenção, auditoria, migração; dados pessoais e o que não pode ser logado.
6. **Integrações**: sistemas externos e autenticação; sincronização contínua/agendada/sob demanda; rate limit, timeout, idempotência, duplicidade, reconexão; mudança de contrato do provedor.
7. **Experiência e interface** (se houver): referência visual; desktop/tablet/mobile; conteúdo real, tom, idioma; acessibilidade (teclado, foco, leitor de tela, contraste).
8. **Arquitetura e operação**: restrições de stack, deploy, latência, custo, prazo; novo módulo, contrato ou dependência; fila, job, cache, storage ou webhook; como observar em produção; rollout e rollback.
9. **Aceite e testes**: critérios Given/When/Then; quais pontos públicos serão testados (unidade, integração, E2E); qual teste falha se a regra principal quebrar; o que é manual e o que precisa de automação.

## 3. Critério de convergência

Pare de perguntar quando você conseguir:

- escrever critérios de aceite para **todos os requisitos Must**;
- descrever o caminho feliz + estados vazio/erro/carregando;
- identificar dados, permissões e integrações afetadas;
- listar arquivos/áreas prováveis e a estratégia de teste;
- separar o que é decisão do que é premissa.

Se a pessoa estiver com pouca disponibilidade, entregue um **rascunho de spec e plano** com defaults marcados e faça só as perguntas que podem invalidar a arquitetura. Não faça mais de **3 rodadas** sem mostrar um artefato concreto.

## 4. Escrever a spec e o plano

### 4.1 Spec — `.specs/<slug>.md`

Use `.specs/_template.md` como estrutura obrigatória (cabeçalho; escopo dentro/fora; contexto e necessidade de negócio; requisitos com ID, prioridade e critério de aceite; fluxos e estados; Acceptance Criteria; o que fazer e não fazer; riscos e dependências; resultado verificável; perguntas abertas e premissas; histórico de refinamento).

Numere specs quando o repositório já usar prefixo (`0000-foundation.md`). **Não copie o template para dentro desta skill**: `.specs/_template.md` é a fonte de verdade e pode evoluir.

Se a spec já existir, não a reescreva do zero: use `refine-spec` para auditá-la e preserve as decisões anteriores.

### 4.2 Plano — `.plans/<slug>-plan.md`

Crie o plano usando o **template de plano de `.docs/RULES.md` §4**. Ele cobre: contexto, objetivo, não-objetivos, usuários e permissões, fluxos e estados, requisitos, contratos de dados, integrações, decisões e premissas, abordagem, arquivos previstos, testes, riscos e rollback, critério de pronto e perguntas abertas.

Regras de qualidade do plano:

- Todo item **Must** tem critério de aceite verificável.
- Toda integração tem caminho de falha.
- Todo dado sensível tem regra de acesso e retenção.
- Toda premissa tem impacto declarado.
- Nenhuma pergunta aberta pode bloquear a implementação sem estar marcada como bloqueante.
- Nada de "implementar a funcionalidade" como passo; os passos precisam ser ações concretas.

## 5. Revisar com a pessoa

Antes de encerrar:

1. Mostre um resumo de 5–10 linhas da spec e do plano.
2. Liste as **perguntas abertas** e o impacto de cada uma.
3. Peça confirmação explícita do escopo e dos critérios de aceite.
4. Se houver mudanças, atualize spec e plano e mostre o diff conceitual.
5. Só marque `Status: pronto para implementar` após a confirmação.

## 6. Handoff

```text
Spec salva em .specs/<slug>.md
Plano salvo em .plans/<slug>-plan.md
Status: pronto para implementar
Próximo passo: implement-me <slug>
```

Não implemente nada nesta skill. Se a pessoa pedir implementação imediata, carregue `implement-me` e siga o fluxo dele.

## Guardrails

- O plano é o que `implement-me` vai seguir à risca: inclua a tabela "Fatias de implementação" (requisitos, testes, status), com E2E nos fluxos de usuário (Playwright, salvo a exceção registrada em `.docs/RULES.md` §2, regra 4), e só marque `pronto para implementar` sem pergunta bloqueante em aberto.
- Não invente requisitos para preencher lacunas; proponha defaults e marque como premissa depois da confirmação.
- Não trate preferência estética como requisito funcional sem confirmar.
- Não ignore restrições de `.docs/ARCHITECTURE.md` e `.docs/BUSINESS.md`.
- Não crie uma spec gigante para uma tarefa pequena; proporcione profundidade ao risco.
- Se houver conflito entre pedido e documentação, exponha o conflito e peça decisão.
- Se a funcionalidade envolver autenticação, permissões, multi-tenancy, dinheiro ou dados pessoais, redobre as perguntas e registre ADR.
