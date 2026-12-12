# 0028 — Grupos de amigos: módulo Groups, membership com convite, só o criador gerencia e travas por grupo

- **Status:** aceito (Bruno Silva, 2026-12-12)
- **Data:** 2026-12-12

## Contexto

A spec `0024-friend-groups-manage` pede grupos ("turmas") com criador e membros, convite por busca restrita, aceite/recusa, saída, remoção e exclusão. Módulos só referenciam `Shared` (ADR 0003/0007/0008); usuários são anonimizados, nunca apagados; a API nunca expõe o `userId` de terceiros.

## Decisão

1. **Módulo novo `Groups`** com `Groups(Id, Name ≤ 60, CreatorId, CreatedAt)` e `GroupMembers(Id, GroupId, UserId, Role, Status {Invited, Member}, InvitedAt, JoinedAt)`; índice único `(GroupId, UserId)`. `GroupMembers.GroupId → Groups` em `Cascade` (excluir o grupo leva as associações, R10); FKs para `AspNetUsers` em `Restrict`, só no host.
2. **Só o criador** convida, cancela convite, remove membro e exclui (decisão de Bruno, 2026-12-12). Membro comum só vê e sai. O criador não sai com outros membros (R6); sozinho, sair exclui o grupo.
3. **Id opaco:** a API expõe `GroupMember.Id` (`memberId`), nunca o `userId`, para que a busca por e-mail não vire e-mail → userId → estatísticas (spec 0022).
4. **Permissões:** grupo inexistente, não membro e convidado recebem o mesmo `404 group-not-found`; `403 not-group-creator` só para membro confirmado em ação de criador.
5. **Concorrência:** isolamento padrão. Toda escrita na membership de um grupo existente abre transação e trava a linha do grupo (`SELECT … FOR UPDATE`) **antes** de ler membership; com a trava, papel, limites e "criador com outros membros" são exatos. O limite de 10 grupos criados usa `pg_advisory_xact_lock(hashtextextended('groups:create:' || userId, 0))` (padrão novo no projeto, pois ainda não há linha a travar). Cada transação trava no máximo um grupo; sem deadlock. O índice único segue como defesa final.
6. **Limites:** 50 membros (membros + convites pendentes) por grupo e 10 grupos criados por usuário; nome de 2 a 60 caracteres.
7. **Contratos em `Shared`:** `IGroupNameLookup` (Notifications resolve o nome do grupo na leitura) e, na fatia de convites, buscas por e-mail (Identity) e nome (Users).

## Alternativas consideradas

- **Serializable/retry:** gera `40001` a tratar; a trava por grupo é mais simples e previsível.
- **Qualquer membro convida:** cresce mais fácil, mas permite puxar desconhecidos; descartado por Bruno.
- **`userId` na API:** mais simples, mas vaza o id de terceiros.

## Consequências

- **LGPD:** `Group.Name` é texto livre e `GroupMember` diz quem se associa a quem. A futura anonimização/exclusão de conta deve remover os `GroupMembers` do titular e excluir os grupos que ele criou (FK `Restrict`); transferência de criação fica fora do escopo.
- Convites pendentes não expiram (dívida).
- Migration `AddGroups` precisa ser aplicada em produção antes do deploy; rollback = reverter o código e manter as tabelas.
