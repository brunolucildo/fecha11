# Plano — Grupos de amigos: criar e gerenciar

- **Status:** rascunho (aguardando validação do Advisor)
- **Slug:** friend-groups-manage
- **Spec:** `.specs/0024-friend-groups-manage.md`
- **Data:** 2026-12-12
- **Branch:** `feat/0024-friend-groups-manage` (a partir da `main` em `2ec43c4`, com 0023 mesclada)
- **Iteração:** `não` (política do projeto): parar ao fim de cada fatia e perguntar. Pendência bloqueante para tudo.

## Contexto

Turma fixa de amigos (P2): conjunto de usuários mutuamente associados, sem estrutura formal. A spec é só o CRUD/membership; o uso em partidas é a spec 0025. Módulos só referenciam `Shared`; usuários são anonimizados, nunca apagados (FKs `Restrict`). Nome de exibição vem de `UserProfile.FullName` (módulo Users, `IUserDisplayNameLookup`); e-mail e verificação vêm de Identity (`IUserEmailLookup`).

## Decisões de Bruno (quiz de 2026-12-12)

- **Busca (R2):** e-mail exato **ou** nome completo exato. Mais de um usuário com o mesmo nome → pede o e-mail (sem listar candidatos).
- **Aviso:** notificação (novos tipos) **e** seção "Meus convites" em `/grupos`.
- **Limites:** até 50 membros por grupo (membros + convites pendentes) e até 10 grupos criados por usuário; nome de 2 a 60 caracteres, sem exigir unicidade.
- **Criador sozinho:** "sair" exclui o grupo (convites pendentes somem junto); com outros membros continua recusado (R6).

## Requisitos

R1–R10 da spec. Acrescentos deste plano: R11 limites (acima); R12 notificações `GroupInvited` (convidado) e `GroupInviteAccepted` (criador); recusa e cancelamento não notificam.

## Decisões técnicas e premissas

- **D1 — Novo módulo `Groups`** (11º; só `Shared`). `Group(Id, Name varchar(60), CreatorId, CreatedAt)`; `GroupMember(Id, GroupId, UserId, Role {Creator, Member}, Status {Invited, Member}, InvitedAt, JoinedAt?)`. Índices: único `(GroupId, UserId)`, `(UserId, Status)`, `(CreatorId)`. FK `GroupMember.GroupId → Group` `Cascade` (mesmo módulo; sustenta R10) e `Group.CreatorId`/`GroupMember.UserId → AspNetUsers` `Restrict` só em `CrossModuleRelationships.cs`. Migration `AddGroups`. O criador nasce como `Creator/Member` (R1).
- **D2 — Rotas** (`/api/v1/groups`, `EmailVerified`; no front, novo rewrite `/api/v1/groups/:path*` e rotas protegidas `/grupos`):
  - `POST /groups` `{name}` → 201; `GET /groups` → grupos em que sou membro; `GET /groups/invitations` → meus convites pendentes (`groupId`, `groupName`, `invitedAt`).
  - `GET /groups/{id}` → só membro confirmado: nome, `isCreator`, membros (`userId`, nome de exibição, papel) e, para o criador, os convites pendentes. Não membro (inclusive convidado) e grupo inexistente → `404` indistinguíveis (R9).
  - `DELETE /groups/{id}` (criador, R10) → 204; membro comum → `403 not-group-creator`.
  - `POST /groups/{id}/leave` → 204; criador com outros membros → `409 creator-cannot-leave` (R6); criador sozinho → exclui o grupo.
  - `DELETE /groups/{id}/members/{userId}` (criador remove membro; não a si mesmo) → 204.
  - `POST /groups/{id}/invitations` `{query}` (criador) → 201 `{ userId, displayName }`; `DELETE /groups/{id}/invitations/{userId}` (criador cancela) → 204; `POST /groups/{id}/invitation/accept|decline` (convidado) → 204.
- **D3 — Quem convida:** só o criador (a spec só define criador/membro e remoção pelo criador; premissa **P1 não confirmada**).
- **D4 — Busca/privacidade:** contrato `Shared/Contracts/Users/IUserAccountFinder` — Identity: `FindIdByEmailAsync(email)` (só e-mail confirmado, comparação normalizada exata); Users: `FindIdsByFullNameAsync(fullName, take)` (igualdade exata sem diferenciar maiúsculas/acentos? **só caixa**, `take` 3). Groups filtra por conta confirmada via `IUserEmailLookup` (valor nulo = não elegível; o e-mail nunca é usado nem devolvido). Resposta traz só o nome de exibição formatado, nunca e-mail. Erros: `404 user-not-found`, `409 user-ambiguous` ("use o e-mail"), `409 already-member`, `409 already-invited`, `409 group-full`, `409 group-limit-reached` (10 criados), `400` convidar a si mesmo. Rate limit dedicado `GroupInvites` (`RateLimiting:GroupInvites:PermitLimit`, padrão 20/min por usuário) contra enumeração; `404` e sucesso indistinguíveis não são possíveis pela spec (§5 pede mensagem específica) — risco residual registrado em `SECURITY.md`.
- **D5 — Notificações:** `NotificationTypes.GroupInvited` e `GroupInviteAccepted`; chave `NotificationDataKeys.GroupId`; nome do grupo resolvido na leitura por `Shared/Contracts/Groups/IGroupNameLookup` (implementado em Groups); `ResolvedNotification.GroupName`; link `/grupos` (aceite leva a `/grupos/{id}` se a chave existir). Publicadas na mesma transação (`SaveChanges`) da mudança. Atores: criador (convite) e convidado (aceite); feed, push e e-mail.
- **D6 — Concorrência:** limites e duplicatas defendidos por índice único `(GroupId, UserId)` + transação com `SELECT … FOR UPDATE` implícito via checagem dentro de transação serializável simples: o convite usa `INSERT … ON CONFLICT DO NOTHING` (0 linhas → `already-invited/member`); contagem de 50 e de 10 criados checada na mesma transação (corrida residual aceita e documentada: pode exceder em 1–2 em disputa extrema).
- **D7 — LGPD:** a futura anonimização/exclusão de conta deve remover `GroupMember` do titular e excluir/transferir os grupos que ele criou (`DATA.md`, `SECURITY.md`).
- **D8 — ADR 0028:** módulo `Groups`, modelo de membership, busca restrita, convite só pelo criador, limites, novos tipos de notificação.
- **Fora do escopo:** transferência de criação, co-administrador, uso do grupo em partidas (0025).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Groups` + migration `AddGroups`: criar, listar, detalhe (com 404 a não membro), excluir, sair (R6 e criador sozinho), remover membro, limites, rate limit base; ADR 0028 | R1, R5–R8, R9, R10, R11 | Integração Postgres real: criação (criador membro), limite de 10 criados e nome 2–60, detalhe/listagem só de membros, 404 a não membro, saída de membro, criador com outros recusado e sozinho exclui, remoção pelo criador (403 a membro, não remove a si), exclusão em cascata, 401/403/429 | pendente |
| 2 | Convites: busca por e-mail/nome exato, convidar, cancelar, aceitar, recusar, listar meus convites, `GroupInvited`/`GroupInviteAccepted` (tipos, renderers feed/push/e-mail, `IGroupNameLookup`) | R2–R4, R12 | Integração: e-mail exato, nome exato, ambíguo, não encontrado, não confirmado, já membro/convidado, grupo cheio, si mesmo, aceita vira membro, recusa remove, cancelar, paralelo sem duplicar, notificações (uma por ação; recusa/cancelamento sem), atomicidade, resposta sem e-mail, rate limit `GroupInvites` | pendente |
| 3 | Front: `lib/groups.ts`, `/grupos` (lista, criar, meus convites), `/grupos/[id]` (membros, convidar, remover, sair, excluir), rewrites/proxy/menu, link do feed | todos | Vitest dos estados (vazio "convide seus amigos", carregando, erros específicos) | pendente |
| 4 | E2E Playwright (criar → convidar → aceitar → ver membros; recusa; saída; criador órfão; exclusão) + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + gates finais | todos | E2E com múltiplos usuários | pendente |

## Registro de registro de módulo (checklist)

`src/Fecha11.slnx` (pasta `/Modules/Groups/`), `Api/Fecha11.Api.csproj`, `Program.cs` (`using`, `AddApplicationPart`, `AddGroupsModule()`, política `GroupInvites` e `Groups`), `Fecha11DbContext`, `CrossModuleRelationships`, migration, contratos, limpeza de teste em `RegistrationTestCleanup.DeleteUsersAsync` e em `MatchCreationTests.CleanupAsync` (apagar `GroupMember`/`Group` antes de usuários).

## Riscos e rollback

Enumeração de contas pela busca (mitigada por exatidão, e-mail nunca devolvido, rate limit). Rollback: reverter o código e manter as tabelas; `Down` da migration apaga grupos reais (confirmação explícita).
