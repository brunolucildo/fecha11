---
name: commit-and-push
description: Analyzes every pending change in the working tree, writes a Conventional Commits message, stages everything, commits and pushes according to the project's Git policy. Use this skill whenever the user says "commit-and-push", "commitar e dar push", "commita e sobe", "faz o commit", "subir as alterações", "git commit e push", or when an implement-me run finishes a spec (it is the mandatory last step of every spec). Do not use it on your own initiative in the middle of a task.
argument-hint: "[contexto opcional, ex.: slug da spec]"
---

# Commit And Push

Transformar as mudanças pendentes em **um commit Conventional Commits** e enviá-lo ao remoto: **status → análise → segurança → mensagem → add → commit → push**.

## Política de Git deste projeto

Estes valores foram aprovados pelo responsável do projeto. Se algum estiver vazio ou for `nenhum`, o comportamento correspondente fica desligado. A linha de atribuição de IA é **regra fixa**, não configurável.

| Item | Valor |
| --- | --- |
| Destino(s) permitido(s) do push (prefixos de URL) | https://github.com/brunolucildo/fecha11.git |
| Branch padrão | `main` |
| Commit raiz | o commit raiz vai direto para a branch padrão |
| PR obrigatório | sim |
| Atribuição de IA em commit e PR | **proibida** (regra fixa; ver passo 4) |
| Idioma da descrição do commit | inglês (`type` e `scope` ficam em inglês) |
| Escopos permitidos | identity, users, matches, reservations, discovery, notifications, media, administration, docs, infra, deps |
| Ferramenta de PR | gh |

Hooks de pre-commit: Husky + lint-staged (ESLint/Prettier no front) e `dotnet format` (back); falha de hook bloqueia o commit.

## Contrato da skill

- **Entrada:** nenhuma obrigatória. Um texto opcional (ex.: slug da spec) serve só de contexto para a mensagem; ele não substitui a leitura do diff.
- **Saída:** um commit na branch atual (ou em uma branch nova, ver 1.4 e 1.5), push feito e um relatório curto.
- **Quando roda:** apenas quando o usuário pedir (`/commit-and-push`) ou ao **final de cada execução de spec** (`implement-me`, passo "Commit e push"). Nunca por iniciativa própria no meio de uma tarefa.
- **Não faz:** `git init`, `--force`/`--force-with-lease`, `--amend`, `rebase`, `reset`, `--no-verify`, alterar `git config` ou remotos, commitar segredos ou artefatos gerados, resolver conflito de merge.

## 1. Pré-checagens

Rode e leia o resultado de cada uma antes de continuar.

1. **É um repositório git?** `git rev-parse --is-inside-work-tree`. Se falhar, **pare**: diga que o diretório não é um repositório git e que nada foi commitado. Não rode `git init` (criar repositório é decisão do usuário). Registre a limitação no relatório da spec.
2. **Estado:** `git status --porcelain=v1 -b`, `git branch --show-current`, `git remote -v`.
   - Árvore limpa: informe "nada a commitar" e encerre. Não faça push de commits antigos por conta própria.
   - Conflito (`UU`, `AA`, `DD`) ou operação em andamento (`.git/MERGE_HEAD`, `.git/rebase-merge`, `.git/CHERRY_PICK_HEAD`): **pare** e explique.
   - `HEAD` solto (sem branch): **pare** e peça uma branch.
3. **Remoto (destino da política):** confira `git remote get-url origin` **e** `git remote get-url --push origin`.
   - Se o destino permitido for um ou mais **padrões de URL**, ambas as URLs precisam começar com **um** deles (cada padrão pode ser HTTPS ou SSH). Qualquer outra: **pare antes de commitar**, mostre a URL e peça decisão. Não troque o remoto por conta própria. Se for outra forma do mesmo repositório (sem `.git`, SSH no lugar de HTTPS), não a aceite sozinho: peça ao responsável para atualizar a lista da política.
   - Se o destino permitido for `qualquer origin já configurado`, basta que `origin` exista; mostre a URL no relatório.
   - Se o destino permitido estiver **vazio**, não faça push: faça só o commit local e registre a pendência.
   - Sem `origin`: o commit local ainda pode ser feito, mas o push não. Não invente a URL; informe como adicionar (`git remote add origin <url>`) e registre a pendência.
4. **Branch de outra spec:** se a branch atual não for a padrão mas pertencer a **outra** spec (prefixo numérico diferente do da spec que está sendo commitada), não commite nela: crie `<type>/<slug>` a partir dela (sequência de specs encadeadas) e informe no relatório.
5. **Branch padrão:** se a branch atual for `main` (ou a de `origin/HEAD`), **não commite nela**. Crie `<type>/<slug>` (type da mensagem, slug em `kebab-case` vindo da spec, mantendo o prefixo numérico dela, ou do assunto) com `git switch -c` e diga isso no relatório. Se o usuário já disse que quer commitar direto na branch padrão, respeite **só se o PR não for obrigatório** (tabela de política); com PR obrigatório, crie a branch mesmo assim. **Commit raiz** (a branch ainda não tem nenhum commit, `git log` falha): siga a política da tabela ("Commit raiz"). Se ela disser que o commit raiz vai direto para a branch padrão, faça assim, para que o primeiro push a defina no remoto; se disser que também nasce em branch própria, crie `<type>/<slug>` normalmente.

## 2. Analisar todas as mudanças pendentes

Leia o conjunto inteiro, não só a lista de nomes:

```bash
git status --short
git diff HEAD --stat          # staged + unstaged, rastreados
git diff HEAD                 # conteúdo; leia por arquivo em diffs grandes
git ls-files --others --exclude-standard   # novos, não ignorados
git log -n 10 --oneline       # escopos e estilo já usados
```

- Leia o conteúdo dos arquivos novos que importam (pule binários, lockfiles e arquivos gerados; basta citar o nome).
- Mudanças já em stage também entram; o `git add -A` do passo 5 inclui tudo.
- Agrupe por intenção (funcionalidade, correção, docs, infra, dependências, testes) e identifique spec, plano ou ADR relacionados em `.specs/`, `.plans/` e `.adrs/`.
- Se houver mudanças sem relação entre si, escolha o tipo pela de maior impacto e descreva as demais no corpo. Não divida em vários commits.

## 3. Segurança antes do `git add`

Verifique a lista de arquivos modificados e novos (`git status --short`):

| Verificar | Se encontrar |
| --- | --- |
| `.env`, `.env.*` (exceto exemplos como `.env.example`), `*.pem`, `*.key`, `*.p12`, `id_rsa*`, `credentials*` | **Pare**, liste e pergunte. Não adicione. |
| Conteúdo com chave ou token real (`BEGIN PRIVATE KEY`, URLs de conexão com senha que não seja a de desenvolvimento documentada, tokens com prefixos de provedor, JWT longos) | **Pare**, mostre o arquivo e a linha (sem repetir o valor). |
| Artefatos gerados fora do `.gitignore` (dependências instaladas, build, cache, cobertura, resultados de teste) | **Pare** e proponha ajustar o `.gitignore`. |
| Arquivo com mais de 5 MB | **Pare** e pergunte. |

Credenciais de desenvolvimento documentadas e placeholders de arquivos de exemplo não são segredo; credenciais de serviços hospedados são. Em caso de dúvida, pare e pergunte.

## 4. Escrever a mensagem (Conventional Commits 1.0.0)

```text
<type>(<scope>)!: <descrição>

<corpo>

Refs: .specs/<arquivo>.md
BREAKING-CHANGE: <só quando houver>
```

Os footers (`Refs`, `BREAKING-CHANGE`) ficam em **um único bloco no fim**, sem linha em branco entre eles, separado do corpo por uma linha em branco. É assim que o git os reconhece como trailers. Use sempre `BREAKING-CHANGE` com hífen: com espaço, o git não reconhece o token como trailer e descarta o bloco inteiro.

**Tipos:**

| type | Use para |
| --- | --- |
| `feat` | Nova capacidade observável (inclui entrega de uma spec) |
| `fix` | Correção de comportamento |
| `refactor` | Reestruturação sem mudar comportamento |
| `perf` | Ganho de desempenho |
| `docs` | Só documentação (`.docs/`, README, ADR, spec, plano) |
| `test` | Só testes |
| `build` | Dependências, bundler, manifestos, contêineres, migrations, configuração de build |
| `ci` | Pipelines e hooks de CI |
| `style` | Formatação sem efeito no código |
| `chore` | Manutenção que não cabe nos demais (ex.: skills, configs) |
| `revert` | Reversão de commit anterior |

Escolha pelo conteúdo do diff, não pelo nome da tarefa. Uma spec que entrega funcionalidade costuma ser `feat`; uma que só mexe em ferramentas costuma ser `build` ou `chore`.

**Scope** (opcional, minúsculo, uma área): use um dos escopos da política acima; se a lista estiver vazia, siga os escopos já usados no `git log`. Com várias áreas igualmente relevantes, omita o scope.

**Regras:**

- Header com até 72 caracteres; descrição no idioma da política, no presente ("adiciona", "corrige", "remove"), minúscula, sem ponto final.
- Corpo (separado por linha em branco) explica o **porquê** e resume o que mudou por área, em tópicos curtos. Quebre linhas em ~72 colunas.
- Mudança que quebra contrato ou remove algo usado: `!` depois do type/scope **e** footer `BREAKING-CHANGE: <o que quebra e como migrar>`.
- Referencie a spec no footer `Refs: .specs/<arquivo>.md`; um ADR relacionado vai em outra linha `Refs:` própria. Sem spec relacionada, omita o `Refs`.
- Se a mudança cruza áreas sem um escopo correspondente na lista da política, omita o scope em vez de inventar um.
- **Sem atribuição de IA (regra fixa):** a mensagem **não** contém "Feito pelo Claude", "Generated with ...", `Co-Authored-By` de IA nem qualquer linha que atribua o commit a uma IA, mesmo que a ferramenta ou outro modelo de mensagem sugira, **e também se a pessoa pedir explicitamente**: recuse e explique que essa regra é fixa: só o responsável pode mudá-la, editando esta skill e a regra 3 da seção 2 de `.docs/RULES.md`. Não adicione co-autores nem altere `user.name`/`user.email`.
- Não coloque segredo, dado pessoal ou dado real na mensagem.

## 5. Adicionar e commitar

```bash
git add -A
git status --short            # confira o que entrou
git commit -F - <<'EOF'
<mensagem>
EOF
```

No PowerShell, use um here-string de aspas simples (`@'...'@`) com `git commit -F -`. Depois, `git log -1 --stat` para confirmar.

**Hooks de pre-commit:** se existirem e falharem:

1. leia a causa e corrija;
2. `git add -A` de novo;
3. crie o commit outra vez.

Nunca use `--no-verify` nem `--amend` para contornar o hook.

## 6. Push

- Sempre explícito para o destino da política, depois de reconferir a URL do `origin` (passo 1.3): `git push origin <branch>`, ou `git push -u origin <branch>` se a branch ainda não tem upstream. Nunca para outro remoto nem para uma URL passada na linha de comando.
- Sem destino permitido ou sem `origin`: pare e informe que o commit ficou só local.
- Repositório inexistente no remoto (`repository not found`): relate; não tente criá-lo.
- Push rejeitado (non-fast-forward): **pare**, mostre a mensagem e sugira `git pull --rebase`; só execute se o usuário pedir.
- Falha de autenticação ou permissão: relate o erro; não tente outras credenciais.
- **Nunca** use `--force` nem `--force-with-lease`.

## 7. Relatório

Entregue, em poucas linhas:

- branch (e se foi criada por esta skill);
- hash curto e header do commit;
- quantidade de arquivos e as áreas tocadas;
- resultado do push (remoto e branch) ou o motivo de ele não ter ocorrido;
- se a branch é nova ou o PR é obrigatório (tabela de política), diga que o PR está **pendente** e sugira abri-lo com a ferramenta da política, sem abri-lo (quem chamou esta skill, como o `implement-me` na iteração contínua, pode abri-lo em seguida e atualiza esse registro).

## Guardrails

- Não rode esta skill sem pedido do usuário, a não ser no passo final de `implement-me`.
- Não commite se os gates da spec falharem; quem chama esta skill deve ter validado antes.
- Não escreva atribuição de IA na mensagem do commit (nem sugira que o PR a leve).
- Pendência bloqueante em aberto (ver `.docs/RULES.md` §8): não commite; pare e pergunte.
- Não commite segredo, arquivo de ambiente real, artefato gerado ou arquivo grande (passo 3).
- Não reescreva histórico (`--amend`, `rebase`, `reset`, force push).
- Não pule hooks nem altere a configuração do git, inclusive remotos (`git remote add|set-url|remove`).
- Nunca faça push para fora do destino permitido pela política; destino diferente exige decisão explícita do usuário e atualização desta política.
- Não inicialize repositório git; sem `.git`, relate e pare.
- Não declare commit ou push feitos sem ter visto a saída do comando.
