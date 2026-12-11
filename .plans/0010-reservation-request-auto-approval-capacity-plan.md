# Plano — Reservation request, automatic approval & capacity

- **Status:** concluído (fatias 1a–3 feitas; revisão final do Advisor: APROVADO COM AJUSTES, ajustes aplicados; PR aberta, merge e aceite do ADR 0013 dependem do Bruno)
- **Slug:** reservation-request-auto-approval-capacity
- **Nota (2026-12-11):** as menções a lista de espera e a `Waitlisted` "sem produtor" neste plano são históricas; a spec 0017 (ADR 0018) passou a produzir `Waitlisted` em rota própria, sem alterar o `occurrence-full` do modo automático nem o `Pending` do manual lotado.
- **Spec:** `.specs/0010-reservation-request-auto-approval-capacity.md`
- **Data:** 2026-12-07
- **Branch:** `feat/reservation-request`, criada de `main` em `26855dd` (0009 já mesclada, PR #17). PR com base `main`.
- **Iteração:** o responsável pediu "sem interrupções": o ciclo vai até o PR da spec, sem merge. Pendência bloqueante (`RULES.md` §8) continua parando tudo (e parou: ver "Decisões do responsável"). `RULES.md` §10 e §2.8 (iteração contínua `não`, PR só a pedido) **não** são alterados: o "sem interrupções" do Bruno, dado em 2026-12-07 para esta spec, é a exceção explícita que autoriza abrir o PR (sem merge) ao fim. A regra fixa 3 (sem atribuição de IA em commit/PR) prevalece.

## Decisões do responsável (2026-12-07, resposta explícita)

1. **D1:** entidade `MatchReservation` no módulo **Reservations**; coluna `ConfirmedCount` em `MatchOccurrence` (Matches) com `CHECK (0 <= ConfirmedCount AND ConfirmedCount <= TotalCapacity)`; contrato em `/Shared` consumido na mesma transação. (Alternativa "tudo em Matches" descartada pelo responsável.)
2. **P1:** usuário sem data de nascimento em partida com `MinAge`/`MaxAge` é recusado com `422 birth-date-required`; partida sem limite de idade não exige.
3. **0006 R8:** a 0010 implementa a regra da 0006: havendo confirmado **além do organizador**, só descrição e instruções adicionais mudam livremente; a **capacidade continua editável, mas nunca abaixo de `ConfirmedCount`**; data, hora, localização e os demais campos ficam congelados. **Leitura adotada (registrada, vetável pelo Bruno):** a capacidade não faz parte do congelamento, porque a nota da 0006 R8 (`.specs/0006-match-creation.md:54`) lista a capacidade numa cláusula própria ("não pode cair abaixo do número de confirmadas"), separada de "data/hora/localização não mudam", e o texto da decisão repete essa cláusula. O Advisor pediu confirmação; a leitura segue o texto aprovado da 0006 e muda só a fatia 1c/R13 se o Bruno preferir congelar também a capacidade.

## Contexto

0006, 0007/0008 e 0009 estão em `main`. Hoje `availableSlots` é proxy (`= totalCapacity`), o botão "Quero jogar" é desabilitado, o endereço completo nunca é devolvido e `Reservations` é esqueleto. Esta spec cria `MatchReservation`, a solicitação com aprovação automática/manual e a trava transacional de capacidade (`BUSINESS.md`: regra mais crítica do produto).

## Objetivo

Usuário autenticado solicita vaga numa ocorrência futura e ativa: automático com vaga → **Confirmed**; manual → **Pending** (sem consumir vaga); automático lotado → recusa. Confirmadas nunca passam da capacidade, nem sob concorrência. `availableSlots` real (capacidade − confirmadas) em listagem, filtro, ordenação e detalhes. Organizador é reserva confirmada desde a criação (e por backfill nas antigas). Quem tem reserva confirmada vê o endereço completo.

## Não-objetivos

- Aprovar/rejeitar/cancelar/remover (0011); lista de espera, notificações (P1); "Minhas partidas" (0012); recorrência (0013); edição independente por ocorrência (0014).
- Nomes/fotos dos confirmados: a escalação mostra só contagem (PII entre usuários).
- Rate limit de criação de reserva (`API.md` A DEFINIR; unicidade + idempotência já bloqueiam repetição): decisão registrada em `API.md`, alinhando `API.md:50` e `API.md:167`.
- Liberar vaga (`ReleaseSeat`): só nasce na 0011 (sem código morto agora).

## Usuários e permissões

- `POST …/reservations`: `Policies.EmailVerified`; `userId` do claim, nunca do body. O organizador recebe `already-reserved`.
- Endereço completo (`street`, `zipCode`) só nos detalhes, só para o dono de reserva **Confirmed** (organizador sempre); coordenadas **nunca**; preview anônimo inalterado; `address` sempre `null` quando não liberado.
- `PATCH /matches/{id}` continua restrito ao organizador (0006), agora com as regras de congelamento.

## Fluxos e estados

- **Automático com vaga:** `201 Confirmed`; tela "Você tá dentro!" + endereço. **Manual:** `201 Pending`; "Pedido enviado, aguardando o organizador".
- **Recusas** (problem types próprios, texto no tom de `BRAND.md`): `occurrence-closed` (partida/ocorrência cancelada ou `StartsAt` ≤ agora), `already-reserved`, `occurrence-full`, `age-not-allowed`, `birth-date-required`.
- **Carregando:** botão em loading; duplo clique não cria duas reservas. **Erro de rede/5xx:** mensagem genérica com retry (idempotente).
- **Edição bloqueada:** `409 match-frozen` (campo congelado, com confirmado além do organizador) e `409 capacity-below-confirmed` (capacidade < `ConfirmedCount`); a comparação do congelamento usa valores normalizados (trim do nome, UF maiúscula, horários em UTC, preço nulo se gratuita, enum sem diferenciar caixa): reenviar o mesmo corpo não dá 409.

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Solicitar reserva em ocorrência ativa e futura | Must | `201` e uma `MatchReservation` criada |
| R2 | Recusa para cancelada/encerrada | Must | `409 occurrence-closed` |
| R3 | Faixa etária | Must | idade na **data da ocorrência**, fuso America/Sao_Paulo, fora de `MinAge`/`MaxAge` → `422 age-not-allowed`; sem data de nascimento e com limite → `422 birth-date-required` (decisão do responsável) |
| R4 | Sem reserva duplicada | Must | `409 already-reserved`; índice único parcial `(UserId, OccurrenceId) WHERE Status IN (Pending, Confirmed)` (permite a 0011 reabrir após cancelar/rejeitar) |
| R5 | Automático com vaga | Must | `Confirmed` na hora, vaga consumida |
| R6 | Automático sem vaga | Must | `409 occurrence-full`, sem lista de espera |
| R7 | Manual | Must | `Pending`, não consome vaga |
| R8 | Concorrência na última vaga | Must | com 1 vaga e N solicitações simultâneas, exatamente 1 `Confirmed`; nunca confirmadas > capacidade; Postgres real, repetido muitas vezes; o `CHECK` do banco é a última barreira |
| R9 | Pendente não consome vaga | Must | `availableSlots` subtrai só `ConfirmedCount` |
| R10 | Endereço após confirmação | Must | `address` só para o dono de reserva `Confirmed`; JSON bruto dos demais sem rua/CEP |
| R11 | Vagas reais | Must | listagem, filtro "com vaga", ordenação por disponibilidade e detalhes usam `TotalCapacity − ConfirmedCount` (direto da coluna) |
| R12 | Organizador confirmado desde a criação + backfill | Must | `POST /matches` cria a reserva `Confirmed` do organizador e `ConfirmedCount = 1` na mesma `SaveChanges`; backfill cria a reserva e ajusta `ConfirmedCount` para as ocorrências existentes |
| R13 | Congelamento e capacidade na edição (0006 R8) | Must | `PATCH`: capacidade < `ConfirmedCount` → `409 capacity-below-confirmed` (checar antes do congelamento); havendo confirmado **além do organizador**, mudança de qualquer campo que não seja descrição, instruções adicionais ou capacidade (≥ confirmadas) → `409 match-frozen`; sem confirmado além do organizador, edição livre como na 0006 |
| R14 | Contador = verdade | Must | `ConfirmedCount` sempre igual ao número de reservas `Confirmed` da ocorrência (teste dedicado) |

## Contratos de dados

**`MatchOccurrence.ConfirmedCount`** (`int NOT NULL DEFAULT 0`, dono Matches) + `CHECK (0 <= ConfirmedCount AND ConfirmedCount <= TotalCapacity)`. Só pode ser alterada pelo contrato `IOccurrenceSeatGate` (e, na criação, por `CreateMatchUseCase`). Capacidade 1 nasce lotada (organizador ocupa a vaga): registrado, validação mínima da 0006 inalterada.

**`MatchReservation`** (módulo Reservations): `{ Id, OccurrenceId, UserId, Status (Pending|Confirmed|Rejected|Cancelled|Removed|Waitlisted, gravado como texto com tamanho máximo, `HasConversion<string>()`), CreatedAt, UpdatedAt }`; tabela `MatchReservations`; FK `OccurrenceId → MatchOccurrences` **Cascade** (ocorrência nunca é apagada fisicamente; cancelar só muda status; mantém a limpeza dos testes), FK `UserId → AspNetUsers` **Restrict**, ambas declaradas só no host (`CrossModuleRelationships`); índice único parcial acima; índice `(OccurrenceId, Status)`.

**Contratos novos em `/Shared`** (implementações nos módulos donos; nenhum módulo importa entidade de outro):
- `IOccurrenceSeatGate.TryConsumeAsync(occurrenceId, ct) → SeatGateResult { Granted | Full | Closed | NotFound }` (Matches): `UPDATE` condicional (`ConfirmedCount + 1` onde `ConfirmedCount < TotalCapacity`, ocorrência e partida ativas, `StartsAt` > agora); 1 linha afetada = vaga; 0 linhas → consulta para distinguir `Full`/`Closed`/`NotFound`. Roda na transação corrente do `DbContext` compartilhado (`ExecuteSqlInterpolatedAsync` entra sozinho na transação aberta). `Status` de `Matches`/`MatchOccurrences` é gravado como **int**: o SQL recebe `(int)…Active` como parâmetro, nunca literal; o "agora" vem do `TimeProvider` como parâmetro, não de `now()`. Os contratos não expõem tipos de Matches (`OccurrenceInfo` com `bool IsAutomaticApproval`, enum próprio de `SeatGateResult`). Operação extra `LockOccurrenceAsync(matchId, occurrenceId, ct)` (Matches): `SELECT … FROM MatchOccurrences o JOIN Matches m … FOR NO KEY UPDATE OF o` na transação corrente, devolvendo o `OccurrenceInfo` lido **sob a trava**.
- `IOccurrenceInfoProvider.GetAsync(matchId, occurrenceId, ct) → OccurrenceInfo?` (Matches): existência/pertencimento, `ApprovalMode`, `MinAge`/`MaxAge`, `StartsAt`, abertura (partida e ocorrência ativas e futura), `OrganizerId`.
- `IUserBirthDateLookup.GetBirthDateAsync(userId, ct) → DateOnly?` (Users).
- `IReservationStatusLookup` (Reservations): `GetStatusAsync(userId, occurrenceId)` (para `myReservationStatus` e `address` nos detalhes) e `HasConfirmedOtherThanAsync(occurrenceId, userId)` (congelamento).
- `IOrganizerReservationInitializer.Add(occurrenceId, organizerId)` (Reservations): adiciona a reserva `Confirmed` ao `DbContext` sem salvar (a criação da partida salva tudo junto).

**API:** `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations` (sem corpo) → `201 { reservationId, status }`; `404 match-not-found` para ids inexistentes ou que não se pertencem; demais erros acima. `GET /api/v1/matches/{id}` ganha `availableSlots` real, `confirmedCount`, `myReservationStatus` e `address { street, zipCode } | null`. `GET /api/v1/matches` ganha `availableSlots` real.

**Migration (host, `Api/Infrastructure/Migrations`):** adiciona `ConfirmedCount` + `CHECK`; cria `MatchReservations`, FKs e índices; **backfill** (SQL guardado numa constante, idempotente, depois dos índices): uma reserva `Confirmed` (`gen_random_uuid()`) para toda ocorrência cujo organizador ainda não tem reserva nela (`WHERE NOT EXISTS`, `ON CONFLICT DO NOTHING`), e `ConfirmedCount` recalculado por `COUNT` de `Confirmed`. `Down` = remover constraint/coluna e `DropTable` (**destrutivo depois de haver uso real**: o rollback apaga todas as reservas reais; só com confirmação explícita, `RULES.md` §7). Produção: migration aplicada manualmente por `dotnet ef` (`ci.yml`); backup de produção ainda A DEFINIR (`INFRASTRUCTURE.md`): registrado.

## Integrações

Nenhuma externa. Logs estruturados de criação de reserva (`UserId`, `OccurrenceId`), best-effort, fora da transação (`OBSERVABILITY.md`); nunca logar a data de nascimento.

## Decisões e premissas

- **D2 (trava de concorrência, ADR 0013):** `UPDATE` condicional atômico (`ConfirmedCount < TotalCapacity`) na mesma transação em que a reserva é inserida. O lock de linha do Postgres serializa as solicitações da mesma ocorrência; o `CHECK` é a barreira final; o rollback da transação desfaz o contador se a inserção falhar (ex.: índice único). Alternativas descartadas: transação `Serializable` com retry (falhas por serialização e laço de retry), `xmin`/rowversion otimista (retry em todo conflito, e o conflito é o caso comum na última vaga), contagem + `INSERT` sem trava (corrida), `SELECT … FOR UPDATE` + `COUNT` (equivalente, mas mantém a contagem derivada em lugar do contador com `CHECK`).
- **D3 (erros):** `409` para conflitos de estado, `422` para idade/data de nascimento; nomes alinhados em `API.md:139` (`capacity-exceeded` do exemplo vira `occurrence-full`).
- **D4 (organizador):** a reserva do organizador é criada em `CreateMatchUseCase` (contrato `IOrganizerReservationInitializer` + `ConfirmedCount = 1`) na mesma `SaveChanges`; sem validação de idade nem trava.
- **D5 (revalidação sob a trava):** as checagens antes da transação (existência, encerramento, duplicada, idade) são só atalho, todas com `AsNoTracking`. Dentro da transação, **nos dois modos** (automático e manual), primeiro `LockOccurrenceAsync` (`FOR NO KEY UPDATE OF o`), e **sob a trava** relê e valida `ApprovalMode`, `MinAge`/`MaxAge` e abertura (partida e ocorrência ativas, futura); só então, no automático, o `UPDATE` condicional do gate; depois o `INSERT`. Assim edição (que também trava) e cancelamento (`UPDATE` na mesma linha) não correm contra uma reserva Pending/Confirmed validada com dado velho. Após rollback por `Full`/`Closed`, consulta se o usuário já tem reserva ativa e, se tiver, devolve `already-reserved` (mesmo usuário em paralelo na última vaga não recebe `occurrence-full`).
- **D6 (transação):** o host não usa `EnableRetryOnFailure` (`Program.cs:60-63`), então `BeginTransactionAsync` direto (como `RegisterUserUseCase`); comentário: se retry for ligado, a unidade vai dentro de `CreateExecutionStrategy().ExecuteAsync` limpando o `ChangeTracker`. Violação de unicidade: o módulo Reservations referencia `Npgsql` (como o Identity) e filtra por `PostgresException { SqlState: UniqueViolation }` **e** pelo nome do índice, desfaz a transação, limpa o tracker e devolve `already-reserved`.
- **D7 (edição):** `UpdateMatchUseCase` lê com `AsNoTracking` e geocodifica **antes** de qualquer trava; depois abre a transação e trava a ocorrência com `FOR NO KEY UPDATE` como **primeira carga rastreada** (ou `ChangeTracker.Clear()` antes), revalida cancelada/iniciada, e só então aplica R13 (`ConfirmedCount` e `HasConfirmedOtherThanAsync` lidos sob a trava) e salva. O `CHECK` é a última barreira: Matches não referencia Npgsql, então uma violação do `CHECK` (que, com a trava, não deve ocorrer) vira 500, sem mapeamento `23514`.
- **D8 (`ConfirmedCount` só pelo gate):** `Property(o => o.ConfirmedCount).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore)`: gravado só no INSERT (o 1 da criação); nenhuma entidade rastreada consegue sobrescrevê-lo. `TotalCapacity` só é alterada em `UpdateMatchUseCase`.
- **D9 (cancelar partida com reservas):** reservas e contador ficam como estão (0011/0012 dependem disso); registrado em `DATA.md`. Partida de capacidade 1 nasce lotada (inclusive para o organizador); a UI informa. O front trata `already-reserved` no retry como sucesso e recarrega os detalhes.
- **P2 (spec §11):** o organizador pode cancelar a própria reserva depois (0011); aqui é só mais um confirmado.
- **P3:** sem rate limit novo.
- **P4:** escalação por contagem, sem nomes/iniciais.
- **P5:** idade calculada na **data da ocorrência** (mais fiel à faixa etária da partida), fuso America/Sao_Paulo.

## Abordagem

1. Contratos em `/Shared`; `ConfirmedCount` + `CHECK` (`ToTable(..., t => t.HasCheckConstraint("CK_MatchOccurrences_ConfirmedCount", ...))`) na configuração de `MatchOccurrence`; entidade/enum/configuração em Reservations; FKs no host; migration com backfill; implementações dos contratos (Matches: gate e info; Users: data de nascimento; Reservations: status lookup e initializer); `Fecha11.Modules.Reservations.csproj` ganha `FrameworkReference Microsoft.AspNetCore.App`, `Microsoft.EntityFrameworkCore` e `.Relational` 10.0.0 e `Npgsql` 10.0.0 (como o Identity); `Fecha11DbContext.cs` ganha `ApplyConfigurationsFromAssembly(typeof(MatchReservation).Assembly)` antes de `CrossModuleRelationships` (sem isso a migration sai sem a tabela); `Program.cs` ganha `.AddApplicationPart(typeof(ReservationsModuleExtensions).Assembly)` (sem isso a rota dá 404); DI. Ordem do `Up`: coluna (default 0) → tabela, FKs e índices → backfill → `CHECK`; `Down`: remove o `CHECK` antes da coluna e `DropTable`. Índice parcial com `HasFilter` sobre `Status IN ('Pending','Confirmed')` (valores como o `HasConversion<string>` grava).
2. `CreateMatchUseCase`: `ConfirmedCount = 1` e `IOrganizerReservationInitializer.Add` no mesmo `SaveChanges`.
3. `RequestReservationUseCase` (Reservations/Application): `IOccurrenceInfoProvider` → fechada? → duplicada (atalho) → idade (`IUserBirthDateLookup`) → transação: `IOccurrenceSeatGate.TryConsumeAsync` (só se automático) → inserir reserva (`Confirmed` ou `Pending`) → `SaveChanges` → `Commit`; erros mapeados; controller fino em Reservations com a rota da spec; log.
4. `ListMatchesUseCase`/`GetMatchDetailsUseCase`: `availableSlots`, filtro e ordenação direto de `TotalCapacity − ConfirmedCount`; detalhes com `confirmedCount`, `myReservationStatus` e `address` condicional via `IReservationStatusLookup`.
5. `UpdateMatchUseCase`: R13 sob lock (D7) + `IReservationStatusLookup.HasConfirmedOtherThanAsync`.
6. Front: botão funcional, estados, faixa confirmada/pendente, endereço completo (ponto de extensão `mode` do componente de localização), escalação por contagem, link para completar o perfil em `birth-date-required`.
7. ADR 0013; correção de `ARCHITECTURE.md` (contrato `IOccurrenceSeatGate`, onde moram as coisas), `DATA.md` (índice parcial, `ConfirmedCount`, status texto), `API.md`, `SECURITY.md`, `BUSINESS.md`/`TESTING.md` se divergirem, `INFRASTRUCTURE.md` (migration manual/backup), mapa do épico.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1a | Persistência e contratos: `ConfirmedCount`+`CHECK`, `MatchReservation`, FKs, migration+backfill, contratos e implementações, reserva do organizador na criação, ajuste da limpeza dos testes | R12, R14 | Integração: criar partida cria 1 reserva `Confirmed` e `ConfirmedCount=1`; `CHECK` rejeita contador fora da faixa (SQL direto); índice parcial impede duplicata ativa e permite nova após `Cancelled` (inserção direta); backfill: SQL em constante executado 2× sobre fixtures sem reserva → 1 reserva por organizador e contador correto; teste "contador = contagem real"; limpeza dos testes: `MatchCreationTests.cs:732-749` (`CleanupAsync`: falta apagar as reservas dos jogadores por `UserId`) e `RegistrationTestSupport.cs:89-103` (`DeleteUsersAsync`: apagar `MatchReservations` por `UserId` antes de remover usuários, FK Restrict) | concluída — `dotnet build` 0 avisos/0 erros; `dotnet format --verify-no-changes` limpo; `dotnet test` em banco vazio: 322 aprovados, 0 falhas (5 testes novos em `MatchReservationPersistenceTests`); verificado de forma independente pela sessão principal |
| 1b | `POST …/reservations` com a trava | R1–R8 | Unitário: idade (aniversário, fuso, data da ocorrência). Integração: automático com vaga; manual pendente sem consumir vaga; lotada; fora da faixa; sem data de nascimento com e sem limite; duplicada; cancelada/encerrada; ids trocados (`404`); 401/403; **concorrência real**: 50 repetições com 2 usuários na última vaga, 20 usuários para 5 vagas, mesmo usuário 5× simultâneo (1 linha, resto `already-reserved`, nenhum 500), sempre conferindo linhas e `ConfirmedCount` no banco; mesmo usuário 5× nos **dois** cenários (capacidade folgada e última vaga: sempre `already-reserved`, nunca `occurrence-full`); N usuários criados uma vez; ocorrências **inseridas direto no banco** (padrão `InsertFixtureAsync`), já com a reserva do organizador e `ConfirmedCount = 1`, para não bater nos rate limits de 100/min; disparo com barreira; localmente, uma rodada sem a trava prova que o teste detecta a corrida (não commitada) | concluída — `dotnet test` em banco vazio (`fecha11_test0008`): 355 aprovados, 0 falhas (+33 testes: regra de idade, integração, concorrência 50×2 usuários/última vaga, 20 usuários/5 vagas, mesmo usuário 5×, revalidação sob trava); build 0 avisos; `dotnet format` limpo; reexecutado de forma independente. Desvios: contratos em `Shared/Contracts/Matches` e `Users` (conforme "Arquivos previstos"); `OccurrenceInfo` sem `OrganizerId`; action `RequestReservation`. Limite: teste negativo (sem a trava) não executado |
| 1c | Vagas reais, endereço condicional, congelamento da edição | R9, R10, R11, R13 | Integração: `availableSlots` com confirmadas e pendentes mistas; filtro e ordenação por disponibilidade (partida lotada some do filtro); detalhes com `address` só para `Confirmed` (JSON bruto dos demais sem rua/CEP; coordenadas nunca); `myReservationStatus`; `PATCH`: capacidade abaixo/igual/acima de `ConfirmedCount` (ordem: `capacity-below-confirmed` antes de `match-frozen`), `match-frozen` só com confirmado além do organizador (reenviar o mesmo corpo não dá 409), descrição/instruções/capacidade livres, edição concorrente com reserva, reserva manual concorrente com mudança de `ApprovalMode`/idade/cancelamento (um dos dois vence, invariante preservado); ajustes dos testes existentes (`MatchDetailsTests` campos novos, comentários de "proxy" em `MatchDiscoveryFiltersTests`/`MatchListingTests`) | concluída — `dotnet test` em banco vazio (`fecha11_test0008`): 371 aprovados, 0 falhas (+16 em `MatchReservedSlotsTests`); `dotnet format` limpo; reexecutado de forma independente. Desvios: `MinimumPlayers` também congela com confirmado além do organizador (não está nos campos livres do plano; vetável); endereço comparado ordinalmente (trim só no nome, como no plano); contrato `ActiveReservationStatus` em `Shared`. Teste existente alterado pelo Tester por contrato novo: `MatchDetailsTests` (conjunto de campos). Corrida residual aceita: edição de endereço pelo organizador entre a leitura e a trava pode deixar coordenadas desatualizadas. Não coberto: reserva manual concorrente com mudança de idade (ApprovalMode/cancelamento cobertos na 1b) |
| 2 | Front: botão funcional, estados, endereço completo, escalação | R1, R5, R7, R10 (UI) | Vitest: estados do botão, mensagem por erro, faixa confirmada/pendente, endereço só com confirmada, retry sem duplicar, ajuste de `match-details.test.tsx` (botão deixa de ser "Em breve"); E2E Playwright: automático (confirma e vê endereço), manual (pendente), lotada, fora da faixa, dois usuários disputando a última vaga com exatamente um confirmado, ajuste de `e2e/match-details.spec.ts` (organizador agora vê o próprio endereço) | concluída — lint e `tsc` limpos; Vitest 23 arquivos/255 testes aprovados; Playwright `reservation-request` + `match-details`: 12/12 (inclui dois usuários em contextos separados disputando a última vaga: 201+409, 1 Confirmed, contador = linhas no banco); reexecutado de forma independente (Vitest e os 12 E2E). Suíte E2E completa do Tester NÃO verde: 3 falhas por rodada, todas na flake pré-existente `confirmar-email` "link inválido" (QA.md, dívidas), em specs diferentes a cada rodada. Desvios vetáveis: manual lotado mantém o botão habilitado; "Partida encerrada" usa o instante da carga; CEP exibido só com dígitos (contrato DATA.md); `already-reserved` tratado como sucesso. Testes existentes alterados por contrato novo: `match-details.test.tsx`, `e2e/match-details.spec.ts` |
| 3 | Docs + ADR 0013 + mapa do épico | — | revisão final do Advisor; gates completos | concluída — docs (ADR 0013 `proposto`, ARCHITECTURE/DATA/API/SECURITY/INFRASTRUCTURE/QA/TESTING, spec e mapa do épico); revisão final do Advisor aplicada (trava no cancelamento, teste determinístico de serialização, ordem de deploy, aria do feedback). Gates finais reexecutados: `dotnet test` 377/377 em banco vazio (testes de concorrência 3x seguidas, 9/9), `dotnet format` limpo, lint/`tsc` limpos, Vitest 255/255, Playwright 12 specs desta spec: 12/12 em 2 de 3 rodadas (1 rodada falhou na flake pré-existente `confirmar-email` "link inválido" no `beforeAll`). Rodada negativa sem a trava NÃO executada |

## Arquivos previstos

- `src/Shared/Contracts/{Matches,Reservations,Users}/*` (contratos acima)
- `src/Modules/Matches/Domain/MatchOccurrence.cs`, `Infrastructure/MatchOccurrenceConfiguration.cs`, `Application/OccurrenceSeatGate.cs`, `OccurrenceInfoProvider.cs`, `CreateMatchUseCase.cs`, `ListMatchesUseCase.cs`, `GetMatchDetailsUseCase.cs`, `UpdateMatchUseCase.cs`, `Presentation/*`
- `src/Modules/Reservations/**` (domínio, configuração, casos de uso, controller, DI, `.csproj`), `src/Api/Infrastructure/Fecha11DbContext.cs`, `src/Api/Program.cs`, `src/Tests/Fecha11.Api.Tests/Identity/RegistrationTestSupport.cs`
- `src/Modules/Users/Application/UserBirthDateLookup.cs` + DI
- `src/Api/Infrastructure/CrossModuleRelationships.cs`, `Migrations/*`, `Fecha11DbContextModelSnapshot.cs`
- `src/Tests/Fecha11.Api.Tests/**` (novos e ajustes); `web/app/matches/[id]/match-details-view.tsx`, `web/components/match-location.tsx`, testes e E2E
- `.adrs/0013-…md`, `.docs/*`, `.plans/p0-core-mvp-breakdown.md`, `.specs/0010-…md` (status e refinamento: R13 e as 3 decisões)

## Testes

- **Unitário:** idade; resultado do gate.
- **Integração (Postgres real):** tudo acima, com a concorrência obrigatória e repetida.
- **E2E (Playwright):** fatia 2.
- **Manual:** checklist de `QA.md`; duas abas com usuários diferentes disputando a última vaga.

## Riscos e rollback

- **Risco crítico:** corrida na última vaga (D2 + `CHECK` + testes repetidos + revisão do Advisor focada).
- **Risco:** contador divergir da verdade (só o contrato o altera; R14 testa; `CHECK` limita).
- **Risco:** lock/deadlock: transação curta, uma linha, sem chamada externa dentro (geocodificação fica fora, D7).
- **Risco:** migration de dados em banco existente: idempotente, testada via SQL em constante.
- **Risco:** testes existentes que assumiam proxy: o Tester ajusta, com justificativa, na fatia que causa a quebra.
- **Rollback:** reverter o PR + `Down` da migration. **Destrutivo depois de uso real** (apaga as reservas): só com confirmação explícita do responsável.

## Critério de pronto

- [ ] R1–R14 com testes verdes, incluindo concorrência repetida contra Postgres real
- [ ] Gates 1–6 de `QA.md`; E2E da spec roda local
- [ ] Nenhuma resposta traz rua/CEP fora do caso Confirmada; coordenadas nunca
- [ ] ADR 0013 (proposto), docs e mapa atualizados
- [ ] Revisão final do Advisor aplicada; commit/push; PR aberto, sem merge

## Decisões vetáveis para o Bruno (registradas também no ADR 0013)

Cada item foi decidido por leitura do texto aprovado ou por padrão conservador e pode ser revertido mexendo só na fatia indicada:

1. **Capacidade não congelada (0006 R8):** a capacidade continua editável com confirmados (nunca abaixo de `ConfirmedCount`). Reverter muda só R13 em `UpdateMatchUseCase` (fatia 1c) e os testes de `MatchReservedSlotsTests`.
2. **P1:** sem data de nascimento em partida com faixa etária → `422 birth-date-required` (decisão explícita do responsável, não é só vetável por leitura).
3. **`MinimumPlayers` congelado:** com confirmado além do organizador, `MinimumPlayers` também congela (fatia 1c; não estava na lista de campos livres do plano).
4. **CEP só dígitos no front:** o endereço liberado mostra o CEP só com dígitos, sem máscara (contrato de `DATA.md`; fatia 2).
5. **Manual lotado habilitado:** em partida manual e lotada o botão "Quero jogar" continua habilitado, porque pendente não consome vaga (fatia 2).

Outros desvios já registrados nas fatias: endereço comparado ordinalmente no congelamento (trim só no nome); "Partida encerrada" no front usa o instante da carga; `already-reserved` num retry é tratado como sucesso no front.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| (nenhuma em aberto: D1, P1 e o alcance da 0006 R8 foram decididos pelo responsável em 2026-12-07) | — | — | — |
| Backup de produção A DEFINIR antes de aplicar a migration em produção | Operacional, fora do código | Não (registrado em `INFRASTRUCTURE.md`) | Bruno |

## Revisão do Advisor (2026-12-07, 2ª rodada)

Veredito: PARAR por uma pergunta (a capacidade congela ou não); resolvida pela leitura do texto aprovado da 0006 R8 (ver "Decisões do responsável", item 3, vetável pelo Bruno). Ajustes incorporados: 2 (trava lê e valida sob lock nos dois modos), 3 (`UpdateMatchUseCase` com `AsNoTracking`, lock como primeira carga rastreada), 4 (mesmo usuário na última vaga → `already-reserved`), 5 (`.csproj`, `ApplyConfigurationsFromAssembly`, `AddApplicationPart`, sem mapeamento `23514`, contratos sem tipos de Matches), 6 (status int, `TimeProvider`), 7 (`SetAfterSaveBehavior(Ignore)`), 8 (fixtures direto no banco), 9 (exceção ao §10/§2.8 registrada), 10 (CHECK, índice parcial, Up/Down), 11 (comparação normalizada), 12 (cancelar mantém reservas), 13 (capacidade 1; retry), 15 (limpeza dos testes), 16 (1a verde sozinha), 17 (fim de linha: normalizar antes do commit), 18 (docs).

## Revisão final do Advisor — ajustes aceitos (2026-12-07)

Veredito: APROVADO COM AJUSTES. Sem bloqueante no código. Desvio de escopo registrado antes de codar:

- I1: o teste negativo "sem a trava" **não prova** detecção sozinho (o `UPDATE` condicional já é atômico e a barreira sincroniza o envio, não a chegada ao banco). Ação: teste permanente determinístico (conexão externa segura a trava, N requisições bloqueiam em `FOR NO KEY UPDATE`, solta, exatamente 1 `Confirmed`) e correção do texto do ADR/plano/QA para não afirmar detecção provada. Rodada negativa local fica como pendência registrada.
- I2: `CancelMatchUseCase` passa a abrir transação e chamar `IOccurrenceSeatGate.LockOccurrenceAsync` como primeira operação (mesma ordem de locks do Update; evita dependência da ordem interna do EF e prepara a 0011). Nova alteração de produção, pequena, coberta pelos testes de cancelamento existentes.
- I3: documentar ordem de deploy (migration → deploy imediato → reexecutar `MatchReservationBackfill.Sql`, idempotente).
- Nits: texto "todas as checagens refeitas sob a trava" corrigido (duplicidade fica com o índice parcial; data de nascimento lida antes); `role`/`aria-live` do feedback do front; `MinimumPlayers` congelado entra nas decisões vetáveis com a consequência (não dá para baixar capacidade abaixo de `MinimumPlayers`); teste unitário do aniversário de 29/02. **Riscos residuais registrados, sem ação:** `lock_timeout` ausente (pool de conexões sob disputa); geocodificação antes da checagem de congelamento (pode gastar cota/devolver 400/503 em vez de 409 em partida congelada).
