# Plano — Grupos de amigos: criar e gerenciar

- **Status:** concluído (fatias 1 a 5) (Advisor validou com ressalvas incorporadas abaixo; Bruno respondeu a pendência de permissão em 2026-12-12)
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
- **Quem convida (Advisor A1, quiz 2026-12-12):** só o criador convida e cancela convites; membro comum só vê a lista e pode sair.
- **Rate limit da busca/convite:** 5/min por usuário (`RateLimiting:GroupInvites:PermitLimit`), como os endpoints sensíveis de autenticação.
- **Repetição:** uma notificação por convite pendente (chave de deduplicação por grupo + convidado); reconvidar é permitido, sem nova notificação enquanto a anterior vale.
- **Criador sozinho:** "sair" exclui o grupo (convites pendentes somem junto); com outros membros continua recusado (R6).

## Requisitos

R1–R10 da spec. Acrescentos deste plano: R11 limites (acima); R12 notificações `GroupInvited` (convidado) e `GroupInviteAccepted` (criador); recusa e cancelamento não notificam.

## Decisões técnicas

- **D1 — Módulo `Groups`** (11º; só `Shared`). `Group(Id, Name varchar(60), CreatorId, CreatedAt)`; `GroupMember(Id, GroupId, UserId, Role {Creator, Member}, Status {Invited, Member}, InvitedAt, JoinedAt?)`. Índices: único `(GroupId, UserId)`, `(UserId, Status)`, `(CreatorId)`; funcional `lower("FullName")` não entra (Users não é nosso). FK `GroupMember.GroupId → Group` `Cascade` (mesmo módulo; R10) e `Group.CreatorId`/`GroupMember.UserId → AspNetUsers` `Restrict` só em `CrossModuleRelationships.cs`. Migration `AddGroups`. Criador nasce `Creator/Member` (R1).
- **D2 — Rotas** (`/api/v1/groups`, `EmailVerified`; restrição `{id:guid}`; rewrite `/api/v1/groups/:path*` e rotas protegidas `/grupos`, `/grupos/:path*`):
  - `POST /groups` `{name}` → 201; `GET /groups` → meus grupos; `GET /groups/invitations` → convites pendentes (`groupId`, `groupName`, `creatorDisplayName`, `invitedAt`).
  - `GET /groups/{id}` → membro confirmado: nome, `isCreator`, membros (`memberId`, `displayName`, `role`, `isMe`) e, só ao criador, convites pendentes (`memberId`, `displayName`). **Nunca `userId` nem e-mail** (A4a): ids opacos são o `GroupMember.Id`.
  - `DELETE /groups/{id}` (criador) → 204. `POST /groups/{id}/leave` → 204 (criador com outros membros → `409 creator-cannot-leave`; sozinho → exclui o grupo). `DELETE /groups/{id}/members/{memberId}` (criador; a si mesmo → `409 creator-cannot-leave`).
  - `POST /groups/{id}/invitations` `{query}` (criador) → 201 `{ memberId, displayName }`; `DELETE /groups/{id}/invitations/{memberId}` (criador) → 204; `POST /groups/{id}/invitations/accept` e `/decline` (convidado) → 204.
- **D3 — Permissões (sempre 404 antes de 403):** grupo inexistente, não membro e convidado → `404 group-not-found` em todas as rotas (exceto `accept`/`decline`, em que o convidado age); membro comum em ação de criador → `403 not-group-creator`; alvo inexistente ou de outro tipo → `404 member-not-found`/`404 invitation-not-found`; `accept`/`decline` sem convite → `404 invitation-not-found`.
- **D4 — Busca/privacidade (Advisor A3/A4):** dois contratos em `Shared/Contracts/Users`: `IUserIdByEmailLookup` (Identity: só e-mail confirmado, `NormalizedEmail` exato) e `IUserIdsByFullNameLookup` (Users: nome exato, até 20 ids); verificação em lote por `IUserVerificationLookup.GetVerifiedAsync(ids)` (Identity, devolve só quem tem e-mail confirmado; não traz e-mail). Normalização do nome: trim, espaços colapsados, sem diferenciar maiúsculas, **diferenciando acentos**. Decisão: excluir quem chama → filtrar verificados → 0 `404 user-not-found`; 1 convida; ≥2 `409 user-ambiguous` ("use o e-mail"). Convidar a si mesmo → `400`. Erros: `409 already-member`, `409 already-invited`, `409 group-full` (50 = membros + convites), `409 group-limit-reached` (10 criados). `query` nunca é logada nem ecoada. Resposta só com o nome de exibição formatado. Rate limit `GroupInvites` 5/min (IP como fallback). **Divergência da spec §9 ("nome de exibição ou e-mail")**: Bruno escolheu nome completo exato; cria um oráculo do `FullName` (quem vê "Rafael M." testa sobrenomes) — risco residual em `SECURITY.md` e linha em §12 da spec.
- **D5 — Notificações:** `GroupInvited` (destinatário convidado, ator criador) e `GroupInviteAccepted` (destinatário criador, ator convidado); chave `NotificationDataKeys.GroupId`; nome via `Shared/Contracts/Groups/IGroupNameLookup.GetNamesAsync(ids)` (em lote; `GroupName` nulo → "um grupo"). Links: `GroupInvited` → `/grupos`, `GroupInviteAccepted` → `/grupos/{id}` (tratamento próprio em `BuildLink`/`IsKnownType`). Feed, push e e-mail (nome do grupo codificado como HTML; conteúdo do usuário vai ao Resend). Recusa, cancelamento e remoção não notificam. Dedupe de convite via `DedupeKey` existente: `group-invite:{groupId}:{userId}`.
- **D6 — Publisher (Advisor A5):** `NotificationPublisher.IsPendingDuplicate` compara hoje só `MatchId`/`OccurrenceId` (nulos iguais): corrigir para comparar também `GroupId`, com teste (dois grupos, mesmo destinatário → 2 linhas) e a suíte de Notifications inteira rodando.
- **D7 — Concorrência (Advisor A2):** isolamento padrão. (1) Toda escrita na membership de um grupo existente abre transação e, como primeiro comando, `SELECT 1 FROM "Groups" WHERE "Id" = @id FOR UPDATE` (zero linhas → `404 group-not-found`, cobre exclusão paralela); nenhuma leitura de `GroupMember` antes do lock. (2) Com o lock, as checagens são exatas (papel, limite de 50, já membro/convidado, "criador com outros membros"). (3) Transições por `UPDATE`/`DELETE` condicionais (`WHERE "Status" = 'Invited'`) exigindo 1 linha afetada, senão `404 invitation-not-found`; notificação só se a linha mudou. (4) Índice único `(GroupId, UserId)` é defesa final: `23505` → `409 already-member/already-invited`. (5) Limite de 10 criados: `pg_advisory_xact_lock(hashtextextended('groups:create:' || @creatorId, 0))` antes de contar; padrão novo, registrado no ADR 0028. (6) Cada transação trava no máximo um grupo (sem deadlock). (7) `SaveChanges` (com a notificação) e commit na mesma transação.
- **D8 — LGPD:** `Group.Name` é texto livre e `GroupMember` diz quem se associa a quem (`DATA.md`). Obrigação da futura anonimização: remover os `GroupMember` do titular, excluir os grupos que ele criou (transferência fora do escopo) e tirá-lo da busca por nome. Convites pendentes não expiram (dívida registrada). Payload de notificação só com `groupId`.
- **D9 — ADR 0028:** módulo `Groups`, modelo, busca restrita, só o criador convida, limites, advisory lock, novos tipos de notificação.
- **Premissas não confirmadas:** convite sem expiração; sem transferência de criação (spec §11, não bloqueante).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Módulo `Groups` + migration `AddGroups`: criar (limite de 10 com advisory lock, nome 2–60), listar, detalhe, excluir, sair (R6; criador sozinho exclui), remover membro, permissões da D3, `IGroupNameLookup`; membros de teste inseridos por seed via DbContext (convites só na fatia 2); ADR 0028 | R1, R5–R10, R11 | Integração Postgres real: criador membro, nome 1/2/60/61 e trim, limite de 10 (exclusão libera; criações paralelas → exatamente 10), detalhe só de membro, 404 a não membro/convidado, JSON sem `userId`/e-mail, saída, criador recusado e sozinho exclui, remoção (403 a membro, 409 a si), cascata, 401/403 | concluída (14 testes `GroupsManageTests`; migration `AddGroups` aplicada; ADR 0028 proposto) |
| 2 | Convites: busca (e-mail/nome), convidar, cancelar, aceitar, recusar, listar meus convites; rate limit `GroupInvites` 5/min; limite de 50 | R2–R4 | Integração: e-mail exato, nome exato, ambíguo (homônimo com um só verificado = convida), não verificado/inexistente → 404, já membro/convidado, grupo cheio, si mesmo, aceite vira membro, recusa apaga, cancelar, convidado não vê o grupo, removido perde o acesso, **paralelos** (dois convites → 1 linha; 49 ocupados → exatamente 50; dois aceites → 204+404; aceite × cancelamento; aceite × exclusão; criador sozinho saindo × aceite), JSON sem e-mail/`userId`/`FullName`, 429 | concluída (24/24 em `Fecha11.Api.Tests.Groups`: 10 novos em `GroupInvitationsTests`, incl. paralelos de limite 50, convite duplicado, aceites e aceite × cancelar/excluir/sair; rate limit 5/min) |
| 3 | Notificações `GroupInvited`/`GroupInviteAccepted`: tipos, chave, `IsPendingDuplicate` corrigido, resolver/links, renderers feed/push/e-mail, dedupe, fallback de grupo excluído | R12 | Integração + renderers: uma por ação, recusa/cancelamento sem, reconvite sem nova, dois grupos → 2 linhas, atomicidade, HTML codificado, fallback; suíte inteira de Notifications verde | concluída (6 testes `GroupNotificationTests`; Groups 30/30, Notifications+Achievements 194/194). Desvio: `NotificationRequest` ganhou `DedupeKey` opcional (publisher ignora chave repetida e evita o índice único); a chave `group-invite:{groupId}:{userId}` é permanente: reconvidar nunca notifica de novo, o convite segue visível em "Meus convites" |
| 4 | Front: `lib/groups.ts`, `/grupos` (lista, criar, meus convites), `/grupos/[id]` (membros, convidar, cancelar, remover, sair/excluir), rewrite, proxy, entrada de navegação, link do feed | todos | Vitest: vazio "convide seus amigos", carregando, erros `user-ambiguous`/`group-full`/`group-limit-reached`, criador sozinho vê "excluir grupo" | concluída (Vitest 826/826, 12 novos em `tests/groups.test.tsx` + proxy; lint, tsc e build ok) |
| 5 | E2E Playwright com múltiplos usuários (criar → convidar → aceitar → ver membros; recusa; saída; criador órfão; exclusão; convidado sem acesso a `/grupos/{id}`) + docs (`API`, `DATA`, `SECURITY`, `ARCHITECTURE`, `TESTING`, `QA`, `INFRASTRUCTURE`) + gates finais | todos | E2E | concluída: `e2e/friend-groups.spec.ts` 6/6; regressão E2E (notificações, push, emblemas, perfil) 15/15 |

## Checklist de registro do módulo

`src/Fecha11.slnx` (pasta `/Modules/Groups/`), `Api/Fecha11.Api.csproj`, `Program.cs` (`using`, `AddApplicationPart`, `AddGroupsModule()`, política `GroupInvites`), `Fecha11DbContext`, `CrossModuleRelationships` (com comentário LGPD), migration, contratos, limpeza em `RegistrationTestCleanup.DeleteUsersAsync` (apagar `Group` por `CreatorId` — cascata leva os membros — e depois `GroupMember` por `UserId`; `MatchCreationTests.CleanupAsync` já chama essa limpeza).

## Riscos e rollback

Enumeração de contas pela busca (exatidão, e-mail nunca devolvido, rate limit 5/min, ids opacos); oráculo de `FullName` (aceito por Bruno). Rollback: reverter o código e manter as tabelas; o `Down` da migration apaga grupos reais (só com confirmação explícita).

## Gates finais

- Backend `dotnet test Fecha11.slnx`: 1164 passaram, **2 falharam** (`MatchListingTests.Item_has_all_card_fields_with_expected_values` e `Free_match_card_has_null_pricePerParticipant`), fora do escopo: o banco local de desenvolvimento acumulou 52 ocorrências futuras de execuções anteriores e a fixture (hoje + 32 dias) cai fora da página de 50 itens; falham também isoladas e não tocam o módulo Groups. A suíte tinha passado 1150/1150 na fatia 1.
- `dotnet format Fecha11.slnx --verify-no-changes`: ok.
- Web: `npm run lint` ok, `npx tsc --noEmit` ok, Vitest 826/826, `npm run build` ok.
- E2E Playwright: `friend-groups.spec.ts` 6/6; `notifications`, `achievement-badges`, `push-notifications`, `profile-preferences` 15/15.
