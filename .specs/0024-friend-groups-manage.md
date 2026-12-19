# 0024 — Friend groups: create & manage

> Spec executável. Preencha todas as seções; `TODO` é lacuna, não requisito.
> Use `create-spec` para criar, `refine-spec` para auditar e `implement-me` para executar.

- **Status:** concluída (mesclada)
- **Slug:** friend-groups-manage
- **Data:** 2026-12-05
- **Atualizado em:** 2026-12-05
- **Owner:** Bruno Silva
- **Relacionados:** `.plans/p2-future-breakdown.md`; `.specs/0005-user-profile-preferences.md`; `.docs/BUSINESS.md` (single-tenant, ADR 0004)

## 1. Escopo

### Dentro do escopo

- Criar um grupo ("turma") com nome.
- Convidar usuários para o grupo (por busca de nome/e-mail — reaproveitando a privacidade de `SECURITY.md`, nunca expondo e-mail de terceiro na busca).
- Aceitar/recusar convite de grupo.
- Sair do grupo (qualquer membro).
- Remover membro (quem criou o grupo).
- Ver a lista de membros do próprio grupo.

### Fora do escopo

- Usar o grupo para convidar todos de uma vez numa partida, ou priorizar partidas do grupo na descoberta → `0025-friend-groups-match-integration`.
- Hierarquia de papéis dentro do grupo (ex.: "co-administrador") — turma simples, só quem criou remove membros.
- Grupo com CNPJ/entidade formal — fora do escopo (decidido por Bruno).

## 2. Contexto

"Grupos" no `ROADMAP.md` (P2), confirmado por Bruno como "turma fixa de amigos" — um conjunto de usuários mutuamente associados, sem estrutura formal. Esta spec é o CRUD/membership; o uso do grupo em partidas é a spec seguinte.

## 3. Necessidade de negócio

| Item                     | Descrição                                                                                            |
| ------------------------ | ---------------------------------------------------------------------------------------------------- |
| Usuário/papel afetado    | Qualquer usuário (criador do grupo; convidado)                                                       |
| Decisão ou ação que muda | Usuário monta a turma com quem costuma jogar, uma vez, em vez de convidar pessoa por pessoa toda vez |
| Resultado esperado       | Grupo com membros confirmados (não só convidados pendentes)                                          |
| Métrica de sucesso       | Nº de grupos ativos com 2+ membros                                                                   |

## 4. Requisitos

| ID  | Requisito               | Prioridade | Critério de aceite                                                                                                                                                                                        |
| --- | ----------------------- | ---------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| R1  | Criar grupo             | Must       | Given um nome de grupo, When criar, Then o grupo existe com o criador como primeiro membro                                                                                                                |
| R2  | Convidar usuário        | Must       | Given um grupo e um usuário encontrado por nome/e-mail exato (não busca aberta por e-mail parcial, para não vazar e-mail de terceiro), When convidar, Then um convite pendente é criado                   |
| R3  | Aceitar convite         | Must       | Given um convite pendente, When o convidado aceita, Then ele vira membro do grupo                                                                                                                         |
| R4  | Recusar convite         | Must       | Given um convite pendente, When o convidado recusa, Then o convite é removido, sem virar membro                                                                                                           |
| R5  | Sair do grupo           | Must       | Given um membro (não o criador), When ele sai, Then deixa de ser membro                                                                                                                                   |
| R6  | Criador sai do grupo    | Must       | Given o criador tentando sair com outros membros ainda no grupo, Then é recusado — ele precisa transferir a criação ou remover todos antes (o grupo não pode ficar "órfão")                               |
| R7  | Remover membro          | Must       | Given o criador do grupo, When remove um membro, Then ele deixa de ser membro                                                                                                                             |
| R10 | Excluir o grupo inteiro | Must       | Given o criador do grupo, When ele escolhe excluir o grupo (em vez de remover membro a membro), Then o grupo e todas as associações de membros deixam de existir, sem exigir que ele remova um a um antes |
| R8  | Ver membros             | Must       | Given um membro do grupo, When abrir o grupo, Then vê a lista de membros atuais                                                                                                                           |
| R9  | Permissão               | Must       | Given um usuário que não é membro, When tentar ver/gerenciar o grupo, Then é recusado                                                                                                                     |

## 5. Fluxos e estados

- **Caminho feliz:** usuário cria o grupo → convida os amigos → eles aceitam → grupo pronto para uso em partidas.
- **Vazio:** grupo recém-criado com só o criador mostra estado "convide seus amigos".
- **Carregando:** ações de convite/aceite mostram carregando.
- **Erro:** usuário não encontrado na busca, convite para quem já é membro — mensagens específicas.
- **Sucesso parcial:** não se aplica.
- **Cancelamento/retry:** convite pendente pode ser cancelado por quem convidou, antes de ser aceito/recusado.

## 6. Acceptance Criteria

- [ ] Given um grupo criado, Then o criador já é membro.
- [ ] Given um convite aceito, Then o convidado vira membro.
- [ ] Given um convite recusado, Then o convidado não vira membro.
- [ ] Given o criador tentando sair com outros membros no grupo, Then é recusado.
- [ ] Given um usuário que não é membro, When tentar ver o grupo, Then é recusado.
- [ ] Given o criador do grupo, When ele exclui o grupo inteiro, Then nenhum membro continua associado a ele, sem precisar removê-los um a um antes.

## 7. O que fazer

1. Migration: `Group`, `GroupMember` (usuário, grupo, papel: criador/membro, status: convidado/membro).
2. Endpoints de criar grupo, convidar, aceitar/recusar, sair, remover, excluir grupo, listar membros.
3. Busca de usuário por nome/e-mail exato, restrita (sem listar e-mails de terceiros em busca parcial — `SECURITY.md`).
4. Tela de gestão de grupo no front.

## 8. O que não fazer

- Não permitir busca de usuário por e-mail parcial (enumeração de usuários).
- Não permitir que o criador saia deixando o grupo órfão.
- Não implementar hierarquia além de criador/membro.

## 9. Riscos e dependências

| Tipo        | Descrição                                                           | Mitigação                                                                                                                                                     |
| ----------- | ------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Dependência | Depende de `0005` (perfil/nome de exibição para mostrar os membros) | Ordem do mapa já garante isso                                                                                                                                 |
| Risco       | Busca de usuário pode virar vetor de enumeração de contas           | Restringir a correspondência exata de nome de exibição ou e-mail completo, nunca parcial, e aplicar o mesmo rate limit de endpoints sensíveis (`SECURITY.md`) |

## 10. Resultado

Como validar que a spec foi atendida:

- **Comando/verificação:** teste de integração cobrindo criação, convite, aceite/recusa, saída, remoção e a regra do criador órfão.
- **Evidência esperada:** suíte de testes passando; grupo real funcionando via UI com múltiplos usuários de teste.
- **Comportamento observável:** convite aceito aparece na lista de membros imediatamente.

## 11. Perguntas abertas e premissas

| Pergunta/Premissa                                                                                                                                              | Impacto                                                                            | Bloqueante? | Quem decide                                             |
| -------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------- | ----------- | ------------------------------------------------------- |
| Transferir a criação do grupo para outro membro (mencionado em R6 como alternativa) — esta spec não implementa a transferência em si, só bloqueia a saída órfã | Médio — sem transferência, um criador que quer sair precisa remover todos primeiro | Não         | Bruno, se quiser pedir a transferência como spec futura |

## 12. Refinamento

| Data       | O que mudou                                                                                                                                                                                                                                                                                                                                  | Motivo                                                                                                                          |
| ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| 2026-12-05 | Spec criada via `breakdown-specs` (modo lote)                                                                                                                                                                                                                                                                                                | Quinta spec do épico `p2-future`                                                                                                |
| 2026-12-05 | Adicionado R10: excluir o grupo inteiro                                                                                                                                                                                                                                                                                                      | Gap real: só havia "sair" e "remover membro"; o criador não tinha como desfazer o grupo de uma vez, só esvaziando-o manualmente |
| 2026-12-12 | Decisões de Bruno na execução: busca por e-mail exato ou nome completo exato (diverge do "nome de exibição" do §9); só o criador convida/cancela; rate limit 5/min; convites geram notificação (uma por convite pendente) e seção "Meus convites"; limites 50 membros / 10 grupos criados / nome 2–60; criador sozinho "sair" exclui o grupo | Fechar lacunas de produto antes de implementar                                                                                  |
