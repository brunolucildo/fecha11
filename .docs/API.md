# API — Fecha11

> **Público:** agentes de código e pessoas que vão atuar no projeto.
> **Fonte de verdade:** este arquivo (convenções); o `OpenAPI`/Swagger publicado pelo back-end, quando existir, é a fonte de verdade do contrato real.
> **Status:** implementado — specs `0001`–`0029` mescladas na `main` (assinatura do organizador desligada em produção até existir adaptador real de pagamento); este documento descreve os endpoints reais de todos os módulos
> **Última revisão aprovada por:** Bruno Silva em 2026-12-04 (seção de autenticação atualizada em 2026-12-06 após a implementação das specs 0003 e 0004; seção de perfil/preferências adicionada em 2026-12-06 após a spec 0005; seção de partidas adicionada em 2026-12-06 após a implementação da spec 0006; seção de listagem/descoberta estendida em 2026-12-07 após a implementação da spec 0008; detalhes e preview de partida adicionados em 2026-12-07 após a spec 0009) · sincronização de status em 2026-12-13 (specs 0001–0029), ainda sem revisão formal de Bruno

## Espaço de URLs e versionamento

- REST, versionado por URL: `/api/v1/...` (sugestão aprovada, rodada de fechamento de arquitetura).
- Rotas em inglês, kebab-case. Exemplos:
  - `GET /api/v1/matches` — descoberta/listagem com filtros.
  - `GET /api/v1/matches/{id}` — detalhes da partida.
  - `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations` — solicitar reserva.
  - `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/{reservationId}` — aprovar/rejeitar/cancelar.
  - `GET /api/v1/me/reservations` — minhas participações.
  - `GET /api/v1/me/matches` — minhas partidas organizadas.

## Autenticação

**Decidido e implementado (spec 0003, ADR 0009):** JWT Bearer de acesso (HS256, 15 min, guardado só em memória no front, nunca em `localStorage`/cookie legível por JavaScript) + refresh token opaco rotativo (30 dias absolutos por família) entregue via cookie `httpOnly`, `SameSite=Lax`, `Secure` fora de `Development`, nome `fecha11_refresh`. Toda rota, exceto registro/login/confirmação de e-mail/reenvio de verificação/`refresh`/recuperação de senha, exige usuário autenticado e com e-mail verificado (policy `EmailVerified`).

**Front-end e back-end como mesma origem para as rotas de sessão:** o front (Next.js) reescreve `/api/v1/auth/:path*` para o back via `rewrites()` (`next.config.ts`, variável server-only `API_ORIGIN`) — o navegador nunca vê essas chamadas como cross-site, o que evita a restrição de cookie de terceiro do Safari/iOS e dispensa CORS/CSRF dedicados para elas. Isso cobre `login`/`refresh`/`logout`/`me`/`change-password` (todas dependem do cookie ou do Bearer de uma sessão já aberta). `register`/`confirm-email`/`resend-verification`/`forgot-password`/`reset-password` (specs 0002/0004) continuam chamando o back diretamente (`NEXT_PUBLIC_API_URL`), sem cookie envolvido — são anônimos por natureza (quem usa não tem sessão ainda).

### Endpoints de sessão

Todos sob `/api/v1/auth/`, Problem Details no erro.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/login` | `{ email, password }` | `200` `{ accessToken, accessTokenExpiresAt, user: { id, email } }` + `Set-Cookie` do refresh token | `401` genérico (credenciais erradas, conta inexistente ou bloqueada — não diferenciável); `403` "email-not-verified" (senha certa, conta não verificada); `429` rate limit |
| `POST /api/v1/auth/refresh` | (lê o cookie) | `200` igual ao login + `Set-Cookie` rotacionado | `401` genérico (cookie ausente/inválido/expirado, ou reuso de token já revogado fora da janela de 30s — revoga a família inteira) |
| `POST /api/v1/auth/logout` | (lê o cookie, se existir) | `200` sempre (idempotente), revoga só o token apresentado, limpa o cookie | — |
| `GET /api/v1/auth/me` | `Authorization: Bearer <access token>` | `200` `{ id, email }` | `401` Problem Details real (`application/problem+json`), sem token ou token inválido/expirado |

### Endpoints de recuperação/troca de senha (spec 0004, ADR 0009 item 8)

Anônimos (`forgot-password`/`reset-password`) ou autenticados (`change-password`), mesma `AuthController`, Problem Details no erro.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/forgot-password` | `{ email }` | `202 Accepted` sempre, independente de o e-mail existir ou de a conta estar verificada (resposta e tempo de resposta idênticos — nunca revela o estado da conta) | — |
| `POST /api/v1/auth/reset-password` | `{ userId, token, newPassword, newPasswordConfirmation }` | `200 OK` sem corpo — também confirma o e-mail e limpa o lockout da conta; revoga **todas** as famílias de refresh token do usuário | `400` Problem Details `invalid-or-expired-reset-link` (token inválido/expirado/já usado, ou `userId` que não corresponde a ninguém — mesmo branch, nunca diferenciado); `400` `ValidationProblemDetails` (nova senha não atende à política, ou confirmação não bate — o token **não** é consumido nesse caso, continua válido para nova tentativa) |
| `POST /api/v1/auth/change-password` | `{ currentPassword, newPassword, newPasswordConfirmation }` (autenticado, `Authorization: Bearer` + cookie `fecha11_refresh`) | `200 OK` sem corpo — revoga todas as famílias de refresh token do usuário **exceto** a da sessão que fez a troca (resolvida pelo cookie apresentado) | `400` Problem Details `incorrect-current-password` (senha atual errada, inclusive se a conta já estiver bloqueada por tentativas anteriores — mesmo lockout de `login`); `400` `ValidationProblemDetails` (nova senha não atende à política); `401` se não autenticado |

A revogação em massa de `reset-password`/`change-password` reaproveita o mecanismo de rotação de refresh token do ADR 0009 (item 5) em vez de duplicá-lo — ver ADR 0009, item 8, para o desenho completo (inclusive a condição de corrida que o desenho precisa evitar).

### Endpoints de perfil e preferências (spec 0005, módulo Users)

Todos sob `/api/v1/me/`, autenticados (`[Authorize(Policy = Policies.EmailVerified)]`), `userId` sempre resolvido pelo claim `ClaimTypes.NameIdentifier` do próprio token — nenhuma rota aceita um `userId` de outro usuário como parâmetro. Mesmo rewrite de mesma origem do front (`next.config.ts`) que as rotas de sessão: `/api/v1/me/:path*` → back. **Sem rate limit** (decisão do plano da spec — não são endpoints sensíveis a força bruta, mesmo raciocínio já aplicado à criação de reserva).

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `GET /api/v1/me/profile` | — | `200` `{ id, fullName, displayName, photoUrl, birthDate, phone, addressStreet, addressCity, addressState, addressZipCode }` — `email` **não** vem deste endpoint (o módulo Users não lê `ApplicationUser.Email`, ADR 0007/0008); o front compõe com `GET /api/v1/auth/me`. `photoUrl` é sempre `null` nesta spec (sem upload real ainda) | `401` sem sessão válida |
| `PUT /api/v1/me/profile` | `{ birthDate, phone, addressStreet, addressCity, addressState, addressZipCode }` — substituição completa (campo `null` limpa o valor salvo); não aceita `fullName`/`photoUrl`/`email` | `200` igual ao `GET`, já com os valores normalizados (telefone/CEP só dígitos, UF maiúscula) | `400` `ValidationProblemDetails` por campo (CEP fora de 8 dígitos, telefone fora de 10–11 dígitos, UF fora da lista de 27, data de nascimento no futuro ou anterior a 1900) — nada é persistido; `401` sem sessão válida |
| `GET /api/v1/me/preferences` | — | `200` `{ id, preferredSportCategories, preferredCompetitionLevels, minPreferredAge, maxPreferredAge, maxDistanceKm, availableWeekdays, preferredTimesOfDay }` — **nunca `404`**: usuário sem preferência salva recebe `200` com arrays vazios e escalares nulos (nenhuma linha é criada pela leitura) | `401` sem sessão válida |
| `PUT /api/v1/me/preferences` | Mesmo formato do `GET` (substituição completa, upsert — cria a linha na primeira escrita). Arrays de enum como **strings** (nomes exatos, sensível a maiúsculas/minúsculas — nunca inteiros; `availableWeekdays` usa os nomes em inglês de `System.DayOfWeek`, ex. `"Sunday"`); duplicatas são removidas silenciosamente | `200` igual ao `GET` | `400` `ValidationProblemDetails` (faixa etária 0–120 com `Min <= Max`, distância 1–500, qualquer string de enum fora do conjunto definido — inclusive uma string numérica como `"0"` ou de caixa diferente como `"sunday"`, rejeitadas de propósito para manter o contrato de nome de enum sem ambiguidade) — nada é persistido; `401` sem sessão válida |

Nome de exibição (`displayName`, R6 da spec): primeiro nome + inicial do último sobrenome (`"Rafael Mendes"` → `"Rafael M."`); nome de uma palavra só retorna como está. Calculado em `DisplayNameFormatter` (módulo Users), exposto em `ProfileResponse` desde já para a spec de criação de partida (`"Organizado por"`) ter uma superfície pronta — mas consumido só via um contrato futuro em `Fecha11.Shared`, nunca referenciando `Users.Application` diretamente de outro módulo.

### Endpoints de partida (spec 0006)

Todos sob `/api/v1/matches`, autenticados (policy `EmailVerified`), **exceto** `GET /api/v1/matches` (listagem) e `POST /api/v1/matches/search-location`, que também aceitam **anônimo** (spec 0031, ver abaixo) e o `GET /{id}/preview` (spec 0009), Problem Details no erro. `OrganizerId` vem sempre do claim do JWT, nunca de um campo do body/rota. `POST`/`PATCH` chamam o Google Maps Geocoding API por trás de `IAddressGeocoder` (ver `INTEGRATIONS.md`) e têm rate limit próprio (`MatchMutations`, ver "Rate limit" abaixo); `cancel` não chama o Google e não tem rate limit dedicado. **Spec 0014:** quatro rotas novas por ocorrência/série (seção "Edição e cancelamento por ocorrência e por série" abaixo); `PATCH`/`cancel` desta tabela passam a valer só para partida de uma ocorrência.

Nota (spec 0009): o problema `match-cancelled` também é devolvido com **`410 Gone`** por `GET /api/v1/matches/{id}` (ver "Endpoints de detalhes da partida"); em `PATCH` continua `409`.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/matches` | `{ name, description?, sportCategoryId, competitionLevelId, minAge?, maxAge?, isFree, pricePerParticipant?, approvalMode, additionalInstructions?, startsAt, endsAt, totalCapacity, minimumPlayers, addressStreet, addressNeighborhood, addressCity, addressState, addressZipCode, recurrenceType?, recurrenceEndDate?, recurrenceCount? }` — todo campo obrigatório é `required` no DTO; ausência vira `400` no model binding, antes mesmo de rodar o controller; os três campos de recorrência são opcionais (spec 0013, abaixo) | `201 Created` `{ id, coverImageUrl, ...demais campos gravados (data/capacidade da primeira ocorrência), occurrenceCount, occurrences: [{ occurrenceId, startsAt, endsAt }] }` (lista ordenada por `startsAt`; 1 item na partida única) | `400` Problem Details por campo ausente/inválido (nome, datas, capacidade, faixa etária, preço, UF/CEP, recorrência, `invalid-sport-category`, `invalid-competition-level`, modo de aprovação, `address-not-geocoded`); `503 geocoding-unavailable`; `429` rate limit |
| `PATCH /api/v1/matches/{id}` | mesmo corpo de `POST` **sem os campos de recorrência** (se enviados, são ignorados como propriedade desconhecida) — **substituição completa, não merge-patch**: qualquer campo obrigatório ausente é `400`, mesmo que o valor já estivesse salvo antes | `200 OK` com os campos atualizados (inclui `occurrenceCount: 1` e `occurrences` com 1 item) | `400` (mesmas validações de `POST`); `403` não-organizador; `404` partida não existe; `409` `series-scope-required` (partida com mais de uma ocorrência: escolha uma data ou a série, spec 0014; **substitui** `series-not-supported` da spec 0013) / `match-cancelled` (partida já cancelada) / `occurrence-already-started` (ocorrência já começou) / `capacity-below-confirmed` (`totalCapacity` menor que `ConfirmedCount`, spec 0010) / `match-frozen` (com confirmado além do organizador, mudança em campo congelado, spec 0010); `503 geocoding-unavailable`; `429` rate limit |
| `POST /api/v1/matches/{id}/cancel` | — | `200 OK` sempre que o chamador for o organizador, mesmo se a partida já estiver cancelada ou a ocorrência já tiver começado/passado (idempotente) | `403` não-organizador; `404` partida não existe; `409` `series-scope-required` (partida com mais de uma ocorrência, spec 0014; antes `series-not-supported`) |

Ordem das checagens em `PATCH`/`cancel`: `404` → `403` → `409 series-scope-required` (spec 0013/0014: mais de uma ocorrência; antes `series-not-supported`; checado **antes** da validação e do geocoder, então `PATCH` de série com corpo inválido ou endereço novo responde `409`, nunca `400`, e o geocoder não é chamado) → `409` (só `PATCH`: `match-cancelled`/`occurrence-already-started`) → `400` (campo obrigatório ausente é checado antes de tudo, no model binding). **Spec 0010:** depois das validações `400`, sob a trava da ocorrência, o `PATCH` ainda checa `409 capacity-below-confirmed` (primeiro) e `409 match-frozen`.

**Congelamento da edição (spec 0010, R13, 0006 R8):** havendo reserva `Confirmed` **além do organizador**, só `description`, `additionalInstructions` e `totalCapacity` mudam; qualquer diferença em nome, categoria, nível, faixa etária, preço/gratuidade, modo de aprovação, horários, `minimumPlayers` ou endereço dá `409 match-frozen`. A comparação usa valores normalizados (trim do nome, UF maiúscula, horários em UTC, preço nulo se gratuita, enum sem diferenciar caixa), então reenviar o mesmo corpo não dá `409`; o endereço é comparado ordinalmente (só o nome sofre trim). `totalCapacity` pode mudar, nunca abaixo de `ConfirmedCount`. Sem confirmado além do organizador, a edição é livre como na 0006.

**Edição e cancelamento por ocorrência e por série (spec 0014, ADR 0017):** quatro rotas novas, todas `[Authorize(Policy=EmailVerified)]`, com `OrganizerId` do claim. Ordem das checagens: `401`/`403 email-not-verified` (política) → `404 match-not-found` (partida inexistente) → `404 match-not-found` (ocorrência inexistente ou de outra partida, mesma resposta) → `403 not-organizer` → `400` (validação, antes do geocoder e do lock) → `409` (sob o lock; na série, parte da checagem também antes do geocoder, sempre revalidada sob o lock).

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}` | `{ startsAt, endsAt, totalCapacity, minimumPlayers }`, os quatro obrigatórios (substitui os 4; nenhum outro campo nem outra data muda). Rate limit `MatchMutations` | `200 OK` `{ matchId, occurrence: { occurrenceId, startsAt, endsAt, totalCapacity, minimumPlayers, confirmedCount, status } }` | `400` por campo (datas futuras, `endsAt > startsAt`, capacidade 1..1000, mínimo <= capacidade, ano <= 9990); `403`; `404`; `409` `match-cancelled` / `occurrence-cancelled` (data já cancelada) / `occurrence-already-started` / `capacity-below-confirmed` / `match-frozen` (com terceiro confirmado só `totalCapacity` muda; mudar `startsAt`/`endsAt`/`minimumPlayers` é `match-frozen`; reenviar o mesmo valor não é mudança); `429` |
| `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/cancel` | — | `200 OK` `{ matchId, matchStatus, occurrenceId, occurrenceStatus }`; idempotente; permitido também depois do início; `matchStatus` só é `Cancelled` quando todas as ocorrências ficaram `Cancelled` | `403`; `404` |
| `PATCH /api/v1/matches/{id}/series?dryRun=` | substituição completa (todos obrigatórios, exceto os opcionais): `{ name, description?, sportCategoryId, competitionLevelId, minAge?, maxAge?, isFree, pricePerParticipant?, approvalMode, additionalInstructions?, addressStreet, addressNeighborhood, addressCity, addressState, addressZipCode, startTime?, durationMinutes?, totalCapacity?, minimumPlayers? }` (sem `startsAt`/`endsAt`). `startTime` (`HH:mm`, horário de Brasília) e `durationMinutes` (1..1440) vão **juntos ou nenhum**; `totalCapacity` 1..1000; `minimumPlayers` <= `totalCapacity` quando os dois vêm. Rate limit `MatchMutations` | `200 OK` `{ dryRun, match: { matchId, name, description, sportCategoryId, competitionLevelId, minAge, maxAge, isFree, pricePerParticipant, approvalMode, additionalInstructions, status, addressStreet, addressNeighborhood, addressCity, addressState, addressZipCode }, results: [{ occurrenceId, startsAt, appliedFields: [...], skipped: [{ fields: [...], reason }] }] }` — `results` só tem as ocorrências futuras ativas | `400` (as mesmas validações de `POST`, mais as dos campos opcionais; antes do geocoder); `403`; `404`; `409` `match-cancelled` / `no-future-occurrences` (nenhuma data futura ativa) / `match-frozen` (com `blockingOccurrences`) / `concurrent-modification`; `400` `invalid-sport-category`/`invalid-competition-level`/`address-not-geocoded`; `503 geocoding-unavailable`; `429` |
| `POST /api/v1/matches/{id}/series/cancel?dryRun=` | — | `200 OK` `{ dryRun, matchStatus, cancelled: [{ occurrenceId, startsAt }] }`; cancela as ocorrências `Active` com `startsAt` futuro (as passadas não mudam); idempotente (segunda chamada devolve `cancelled: []`); `matchStatus` `Cancelled` só quando todas as ocorrências ficam `Cancelled` | `403`; `404` |

Regras (spec 0014, ADR 0017):

- **`dryRun=true`** (só nas duas rotas de série; parâmetro ausente é envio real, `dryRun=false`): roda a **mesma lógica** sob os mesmos locks, faz **rollback** e devolve o mesmo formato com `dryRun: true`, sem persistir nada e **sem chamar o geocoder** (só a pré-checagem). O front usa para o resumo ("quantas datas") e para avisar antes que campos compartilhados estão travados.
- **`match-frozen` na série (opção A, ADR 0017):** campo congelado do `Match` (nome, categoria, nível, idades, preço/`isFree`, `approvalMode`, endereço) alterado **com terceiro `Confirmed` em alguma data futura ativa** recusa a operação **inteira** (nada é aplicado) e devolve a extensão `blockingOccurrences: [{ occurrenceId, startsAt }]` com as datas que bloqueiam (sem nome nem id de pessoa). `description` e `additionalInstructions` são sempre livres. Reenviar o mesmo corpo não é mudança (mesma normalização do `PATCH` legado).
- **Campos de ocorrência na série** aplicam só às futuras ativas; passadas e canceladas **nunca** mudam e não aparecem em `results`. `startTime`+`durationMinutes` mantêm a **data local de cada ocorrência** e trocam hora e duração. `skipped` só aparece quando o valor **mudaria** naquela data; `reason`: `HasConfirmedParticipants` (hora/duração/mínimo com terceiro confirmado), `CapacityBelowConfirmed` (`totalCapacity` menor que `confirmedCount`), `WouldStartInPast` (a nova hora já passou), `MinimumAboveCapacity` (mínimo maior que a capacidade da data).
- **`concurrent-modification` (409):** o endereço persistido mudou entre a geocodificação e o lock sem coordenadas novas para ele; nada é gravado, tente de novo. Endereço e coordenadas sempre são gravados como par.
- **`/series` em partida de uma ocorrência e `/occurrences/{occurrenceId}` em partida única são aceitos** (série de 1 = partida única).
- **Reservas intactas:** cancelar ocorrência ou série não rejeita nem altera reservas nem `confirmedCount`; a leitura (`/me/reservations`) classifica como `MatchCancelled`.
- **`dryRun` e rate limit (O9):** `dryRun=true` também consome o rate limit `MatchMutations` do `PATCH /series`; cada edição de série pelo front são 2 chamadas (simulação + envio real, que o front manda com `?dryRun=false` explícito).
- **`PATCH /api/v1/matches/{id}` legado (partida única):** também responde `409 concurrent-modification` quando o endereço persistido mudou entre a geocodificação e o lock sem coordenadas novas (mesma regra da série).
- **Rate limit:** `MatchMutations` nos dois `PATCH` novos; os dois cancelamentos não têm rate limit dedicado (não chamam o Google).

**Recorrência na criação (spec 0013, ADR 0016):** campos opcionais do `POST`; ausentes = `Single` (comportamento anterior idêntico, 1 ocorrência).

| Campo | Regra |
|---|---|
| `recurrenceType` | `Single`\|`Daily`\|`Weekly`\|`Biweekly`\|`Monthly` (nome exato do enum, caixa não importa; número ou lista como `"Daily,Weekly"` é `400`); padrão `Single` |
| `recurrenceEndDate` | `yyyy-MM-dd`, data **local** America/São Paulo, **inclusiva**; não pode ser anterior à data local de `startsAt` |
| `recurrenceCount` | inteiro, **inclui a primeira ocorrência** |

Validações (`400` por campo, mensagens em PT, antes do geocoding): `Single` com `recurrenceEndDate` ou `recurrenceCount` é recusado; série exige **exatamente um** dos dois limites; a série precisa ter de **2 a 52** ocorrências (1 data = `Single`; acima de 52 a mensagem explica o limite; com data final a contagem é calculada antes de criar qualquer coisa); a duração (`endsAt - startsAt`) deve ser menor que o intervalo (1, 7 e 14 dias; mensal usa 28), senão `400` em `endsAt`; `startsAt` com ano acima de 9990 é `400`. Geração: ocorrência `k` = início original deslocado `k` passos no horário local -03:00 (`Daily` +1 dia, `Weekly` +7, `Biweekly` +14, `Monthly` `k` meses a partir do original, sem deriva; dia inexistente vira o último dia do mês); cada ocorrência nasce com a capacidade do template, `ConfirmedCount = 1` e o organizador `Confirmed`, tudo numa única transação (falhou, nada persiste); 1 chamada ao geocoder por criação.

`sportCategoryId` ∈ `{"Futsal", "Society", "Campo"}`, `competitionLevelId` ∈ `{"Recreativo", "Rachao", "Campeonato"}` (seed fixo, dado de referência — sem endpoint de consulta nesta spec; o front usa um array constante local). `approvalMode` ∈ `{"Manual", "Automatic"}`, sem default — ausente ou inválido é `400` (nunca assume um modo silenciosamente).

`coverImageUrl` é uma URL **relativa** (ex.: `/brand/match-cover-fallback.svg`), servida pelo front, não pela API — não é uma coluna persistida, é uma constante calculada na resposta. Funciona porque o front resolve essa URL contra a própria origem; não depende do rewrite `/api/v1/matches/:path*`.

### Endpoints de listagem de partida (spec 0007, estendida pela spec 0008)

`GET /api/v1/matches` — **anônimo ou autenticado** (spec 0031, `[AllowAnonymous]`; autenticado exige policy `EmailVerified`), rate limit `PublicMatchList` só para anônimo (ver "Listagem sem conta" abaixo); para o logado segue sem limite (leitura, não sensível a força bruta/custo externo). Devolve as ocorrências futuras e ativas (nunca canceladas, nem a partida nem a ocorrência), filtradas e ordenadas conforme os parâmetros abaixo; sem localização/filtros/ordenação explícita, mantém o comportamento de 0007 (ordenada por `startsAt` crescente com desempate por `occurrenceId` crescente).

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `GET /api/v1/matches?page=&pageSize=&lat=&lng=&radiusKm=&sportCategoryId=&competitionLevelId=&minAge=&maxAge=&isFree=&hasAvailableSlots=&startsOnDate=&dayOfWeek=&timeOfDay=&sortBy=` | Query string, todos opcionais e normalizados em vez de rejeitados (ver "Paginação" e "Parâmetros de descoberta/filtros (spec 0008)" abaixo) | `200 OK` `{ items: [{ matchId, occurrenceId, name, sportCategoryId, competitionLevelId, startsAt, endsAt, isFree, pricePerParticipant, totalCapacity, availableSlots, coverImageUrl, distanceKm, latitude, longitude }], page, pageSize, totalCount, hasNextPage }` | nenhum — rota de leitura sem efeito colateral, todo parâmetro inválido (qualquer que seja o tipo) é tratado como ausente, nunca `400` |

`availableSlots` (desde a spec 0010) é real: `totalCapacity - confirmedCount`, lido direto da coluna; reservas `Pending` não contam. `distanceKm` (spec 0008) só vem preenchido (não `null`) quando a localização de referência é conhecida (`lat`/`lng` válidos, ver abaixo).

**Spec 0016 (ADR 0022):** cada item traz `latitude` e `longitude` **aproximadas** — a coordenada armazenada da partida **arredondada a 2 casas decimais** (≈ 1,1 km, `MidpointRounding.AwayFromZero`) —, só para posicionar o pin do mapa; **nunca** a coordenada real. Estão sempre presentes (a partida sempre tem local), com ou sem `lat`/`lng` de referência. `distanceKm` passa a vir **arredondado a 1 casa decimal** (mesma regra de `GET /matches/{id}`); a ordenação `sortBy=Distance` continua usando a distância real do banco, não o valor arredondado. Nenhum outro endpoint devolve coordenada (detalhes, preview, `/me/matches` e `/me/reservations` seguem sem).

#### Listagem sem conta (spec 0031, ADR 0035 `proposto`)

`GET /api/v1/matches` responde também **sem `Authorization`**. Mesmos parâmetros e normalização da 0008; o que muda:

- **Resposta anônima:** `200 OK` `{ items, page, pageSize, totalCount, hasNextPage }` com **16 chaves por item** (`matchId, occurrenceId, name, sportCategoryId, competitionLevelId, startsAt, endsAt, isFree, pricePerParticipant, totalCapacity, availableSlots, coverImageUrl, distanceKm, organizerRating, fromMyGroups, isFeatured`): as 18 do logado **sem `latitude` e `longitude`** (as chaves não existem no JSON; não vêm `null`). `fromMyGroups` é sempre `false` e o parâmetro `fromMyGroups=true` é **ignorado** (devolve a lista geral). `distanceKm` com 1 casa, igual ao logado. Nunca `organizerId`, endereço nem descrição. O logado recebe a resposta de sempre (18 chaves, com as coordenadas aproximadas da 0016).
- **Erros:** `401` Problem Details `unauthenticated` quando o cabeçalho `Authorization` está presente e o token é inválido, expirado ou não-Bearer (nunca cai em anônimo, para o cliente renovar a sessão); `403` `email-not-verified` para token válido sem e-mail verificado; `429` do limite por IP (só anônimo; Problem Details do rate limiter).
- **Cabeçalhos de resposta:** `Cache-Control: no-store` e `Vary: Authorization`.
- **Rate limit:** `PublicMatchList`, `RateLimiting:PublicMatchList:PermitLimit` (padrão 60/min por IP, só para quem não está autenticado; token inválido consome a cota do IP). Ver `INFRASTRUCTURE.md`.
- **`POST /api/v1/matches/search-location` anônimo:** mesmo contrato e erros da tabela acima; o limite é o da policy `LocationSearch` (por usuário; sem usuário, por IP).

#### Parâmetros de descoberta/filtros (spec 0008)

Todo parâmetro abaixo chega como `string?` no controller (`MatchesController.GetAll`) e é parseado manualmente — nunca tipado diretamente (`[FromQuery] double?`/`bool?`/enum), porque o model binding automático do `[ApiController]` devolveria `400` para um valor inválido, o que violaria a regra "rota de leitura nunca rejeita, só normaliza" (mesmo princípio de `page`/`pageSize`, 0007). Qualquer valor malformado por qualquer um dos critérios abaixo é tratado exatamente como "parâmetro ausente" — nunca `400`.

| Parâmetro | Formato aceito | Efeito |
|---|---|---|
| `lat`, `lng` | `double`, cultura invariante (`NumberStyles.Float`), finito (rejeita `NaN`/`Infinity`); `lat` ∈ `[-90,90]`, `lng` ∈ `[-180,180]`. **Tudo-ou-nada:** se só um dos dois for válido, os dois viram "sem localização" | Localização de referência para raio/distância (R1–R4). Sem localização conhecida: nenhum raio é aplicado, `distanceKm` não aparece (`null`), e `sortBy=Distance` cai em `Soon` (R13) |
| `radiusKm` | um exato de `5\|10\|20\|30\|50`; qualquer outro valor (ou ausente), com localização conhecida, usa o default **10 km** | Raio aplicado via `ST_DWithin` (`IsWithinDistance`, usa o índice GiST sobre `MatchLocation.Coordinates` — ver `DATA.md`) — sem efeito se a localização não é conhecida |
| `sportCategoryId`, `competitionLevelId` | um único parâmetro `string?` com valores separados por vírgula (ex. `sportCategoryId=Futsal,Society`), com trim e remoção de entradas vazias — **não** é repetição do parâmetro na query string | Filtro OU dentro da dimensão, E entre dimensões diferentes (R12). Um valor que não existe no seed (`SportCategory`/`CompetitionLevel`) não invalida os demais — é só um valor a mais que o `IN` gerado não encontra; uma lista só com valores desconhecidos aplica o filtro normalmente e retorna vazio para essa dimensão (decisão deliberada, não é "parâmetro ausente") |
| `minAge`, `maxAge` | inteiro `[0,120]`, validado individualmente; se só um vier válido, o outro assume o limite aberto correspondente (`minAge` sozinho = `[minAge,∞)` → internamente `maxAge=120`; `maxAge` sozinho = `[0,maxAge]` → internamente `minAge=0`); se os dois vierem válidos e `minAge > maxAge`, ambos são descartados | Sobreposição de faixa contra `[Match.MinAge, Match.MaxAge]` (`null` em qualquer um deles = sem limite naquele lado) |
| `isFree` | só a string exata `"true"` (ordinal, case-sensitive) ativa o filtro; qualquer outro valor (inclusive `"false"`) é "ausente" | Só partidas com `Match.IsFree=true` |
| `hasAvailableSlots` | mesma regra de `isFree` | Só ocorrências com `AvailableSlots > 0` (`ConfirmedCount < TotalCapacity`); desde a spec 0010 uma partida lotada sai do filtro. A ordenação por disponibilidade também usa `TotalCapacity - ConfirmedCount` |
| `startsOnDate` | `yyyy-MM-dd` exato (`DateOnly.TryParseExact`, cultura invariante), interpretado no fuso America/São Paulo | Só ocorrências dentro do dia local informado (ver `DATA.md` para a semântica canônica do fuso) |
| `dayOfWeek` | nome exato de um membro de `System.DayOfWeek` (PascalCase — `Sunday`…`Saturday`), `Enum.TryParse(ignoreCase: false)` + `Enum.IsDefined`; **nunca aceita valor numérico** | Só ocorrências cujo `StartsAt`, convertido para hora local, cai nesse dia da semana |
| `timeOfDay` | nome exato de um membro de `MatchTimeOfDay`: `Manha`\|`Tarde`\|`Noite` (mesma regra de `dayOfWeek`, nunca numérico) | Janela de horário local (ver `DATA.md` para os limites exatos de cada janela) |
| `sortBy` | nome exato de um membro de `MatchSortOrder`: `Soon`\|`Distance`\|`Recent`\|`Availability` (PascalCase, mesma regra de `dayOfWeek`/`timeOfDay`, nunca numérico); valor ausente/não reconhecido cai no default `Soon` | Ordenação da lista (R11), desempate estável em todas, mas não igual em todas: **`Soon`**, **`Recent`** e **`Distance`** desempatam direto por `OccurrenceId` ascendente; **`Availability`** desempata primeiro por `MatchOccurrence.StartsAt` ascendente e só depois por `OccurrenceId`. **`Soon`** ordena por `MatchOccurrence.StartsAt` ascendente (default, inclusive sem localização conhecida); **`Recent`** ordena por `Match.CreatedAt` descendente — não confundir os dois: "mais recente" é sobre quando a partida foi criada, não sobre quando ela vai acontecer; **`Distance`** ordena por `ST_Distance` ascendente, só com localização conhecida (sem ela, cai em `Soon`); **`Availability`** ordena por `TotalCapacity` descendente |

### Endpoints de detalhes da partida (spec 0009)

`{id}` é o `Match.Id` (como em `PATCH`/`cancel`). **Spec 0013:** a resposta mostra a ocorrência escolhida por `?occurrenceId=<guid>`; sem o parâmetro, a próxima ocorrência `Active` com `startsAt` no futuro, e, se não houver, a de maior `startsAt` (partida única, passada ou cancelada inalterada). `occurrenceId` inválido, vazio, inexistente ou de outra partida é `404 match-not-found` (nunca `400`; não vaza existência). Vale para os dois endpoints abaixo. O endereço completo (rua, CEP) e as **coordenadas nunca** aparecem em nenhuma das duas respostas.

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `GET /api/v1/matches/{id}?latitude=&longitude=&occurrenceId=` | Autenticado (policy `EmailVerified`). `latitude`/`longitude` opcionais; só valem **os dois juntos e válidos** (lat -90..90, lng -180..180, finitos); caso contrário são ignorados, nunca `400` | `200 OK` `{ matchId, occurrenceId, name, description, sportCategoryId, competitionLevelId, minAge, maxAge, isFree, pricePerParticipant, approvalMode, additionalInstructions, startsAt, endsAt, totalCapacity, minimumPlayers, availableSlots, confirmedCount, myReservationStatus, myReservationId, isOrganizer, myLastOutcome, organizerDisplayName, neighborhood, city, state, address, distanceKm, coverImageUrl, occurrenceCount, occurrences: [{ occurrenceId, startsAt, status, availableSlots }], occurrenceStatus }` | `401`; `403` e-mail não verificado; `404` `match-not-found` (id inexistente ou `occurrenceId` inválido/de outra partida); `410` `match-cancelled` (partida cancelada) |
| `GET /api/v1/matches/{id}/preview?occurrenceId=` | **Anônimo** (`[AllowAnonymous]`), sem body; aceita só `occurrenceId` (spec 0013) e devolve o `startsAt` da ocorrência escolhida, **sem** lista de datas nem contagens. Rate limit `MatchPreview` | `200 OK` `{ name, sportCategoryId, startsAt, coverImageUrl }` — só esses 4 campos | `404` para id inexistente, partida cancelada, **ocorrência cancelada** (spec 0014, série ativa) **e** `occurrenceId` inválido/de outra partida, com corpo idêntico (não diferencia, evita enumeração de estado); `429` rate limit |

Detalhes:

- `occurrenceStatus` (spec 0014) é o status (`Active`|`Cancelled`) da ocorrência exibida. Data cancelada de **série ativa** responde `200` com `occurrenceStatus: "Cancelled"` (o front mostra "Data cancelada" e desabilita "Quero jogar"); `Match` cancelado (todas as datas canceladas) segue `410`. Sem `occurrenceId`, a escolha é a próxima ocorrência ativa futura, senão a última **não cancelada**, senão a última.
- `occurrences` (spec 0013) lista **todas** as ocorrências da partida, ordenadas por `startsAt` (sempre presente; 1 item na partida única), só com `occurrenceId`, `startsAt`, `status` (`Active`|`Cancelled`) e `availableSlots`; nenhum dado de terceiros. `occurrenceCount` é o total. Cada ocorrência é reservável de forma independente (reservar/cancelar numa não muda as outras).
- `distanceKm` é `null` sem localização válida e, com ela, **arredondado a 1 casa decimal no back** (`MidpointRounding.AwayFromZero`), para dificultar trilateração por chamadas com pontos arbitrários (ver `SECURITY.md`).
- `organizerDisplayName` é o nome de exibição (`"Rafael M."`, via contrato `IUserDisplayNameLookup`, ADR 0012); sem perfil ou sem nome vira `"Organizador"`. Nunca e-mail, telefone ou `OrganizerId`.
- `availableSlots` = `totalCapacity - confirmedCount` (spec 0010); `confirmedCount` é só a contagem (nenhum nome/foto dos confirmados). `myReservationStatus` é `"Pending"`, `"Confirmed"` ou `null` (sem reserva ativa do usuário do token). **Spec 0011:** `myReservationId` é o id da reserva ativa do usuário do token (`null` sem reserva ativa; é o id que o front usa em `.../cancel`); `isOrganizer` é `true` só para o organizador (booleano; o id do organizador nunca é serializado); `myLastOutcome` é `"Rejected"` ou `"Removed"` quando não há reserva ativa e a reserva mais recente do usuário na ocorrência (por `UpdatedAt`) terminou assim, senão `null` (reserva `Cancelled` ou ausente não gera aviso). Se o usuário pedir de novo, volta a ter reserva ativa e `myLastOutcome` vira `null`. `address` é `{ street, zipCode }` **só** quando o usuário do token é o organizador ou tem reserva `Confirmed` na ocorrência; senão é `null`. Coordenadas nunca vão na resposta. Partida já passada é exibida normalmente.
- `404` x `410` na rota autenticada: a tela precisa distinguir os dois estados. No `preview` anônimo ambos são `404`.
- O `preview` é consumido pelo servidor do Next (`generateMetadata`), que o cacheia por minutos; por isso o limite é generoso (ver "Rate limit").

### Capa da partida (spec 0015, ADR 0023)

Todos exigem sessão com e-mail verificado; os de escrita só o **organizador**, com a ordem de checagens `404 → 403 → 409 → 400` (a mesma de `PATCH`). A capa pertence à **partida inteira** (série incluída): editar ocorrência ou série nunca a altera. Cancelada → `409 match-cancelled`; encerrada (nenhuma ocorrência ativa que ainda não terminou) → `409 match-ended`; participantes confirmados **não** bloqueiam.

| Endpoint | Corpo | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/matches/{id}/image` | `multipart/form-data`, campo `file` (JPEG/PNG/WebP, até 5 MB) | `200 { coverImageUrl, coverImageSource: "Upload" }` | `400 invalid-image`, `400 unsupported-image-type`, `413 image-too-large`, `409 cover-conflict`, `503 image-storage-unavailable` |
| `DELETE /api/v1/matches/{id}/image` | — | `204` (idempotente) | `409 cover-conflict` |
| `POST /api/v1/matches/{id}/image/place-lookup` | — (usa o **endereço** da partida) | `200 { photoUri, attributions: [{ displayName, uri }], selectionToken }` (nada é gravado) | `404 place-image-not-found`, `503 place-lookup-unavailable` |
| `PUT /api/v1/matches/{id}/image/place` | `{ selectionToken }` | `200 { coverImageUrl, coverImageSource: "GooglePlace" }` | `400 invalid-selection` (token expirado, de outra partida ou de outro usuário), `409 cover-conflict` |
| `GET /api/v1/matches/{id}/place-image` | — | `200 { photoUri, attributions }`, `Cache-Control: private, max-age=120` | `404 place-image-not-found`, `503 place-lookup-unavailable` |

- `coverImageUrl` continua sendo uma string em `MatchResponse`, listagem, detalhes e preview: `Upload` → URL pública do objeto no Supabase Storage; `None` e `GooglePlace` → imagem de fallback da marca. Só os **detalhes** ganham `coverImageSource` (`None`/`Upload`/`GooglePlace`), para o front saber que deve buscar `place-image`. Cartões, listagem, preview e `og:image` nunca usam a foto do Google.
- O arquivo é regravado no servidor: JPEG q85, lado maior ≤ 1600 px, **sem EXIF**, orientação aplicada. O tipo é decidido pelos bytes, não pelo nome nem pelo `Content-Type`.
- `selectionToken`: selado com Data Protection, validade de 10 min, amarrado a `{matchId, userId, placeId}`; o `PUT` nunca aceita `placeId` do cliente.
- Troca por compare-and-set: se outra requisição mudou a capa no meio, a perdedora devolve `409 cover-conflict` e apaga o objeto que acabou de gravar; o objeto antigo só é apagado depois do commit.
- `photoUri` e a atribuição do Google **nunca são gravados** (a URL é temporária e a atribuição é por foto); só o `place_id` fica no banco.

### Busca manual de localização (spec 0008, fatia 1b)

`POST /api/v1/matches/search-location` — **anônimo ou autenticado** (spec 0031, `[AllowAnonymous]`; autenticado exige `EmailVerified`; token inválido = `401`), corpo JSON (nunca `GET`+query string): o endereço buscado manualmente pode ser PII do próprio usuário que está procurando partidas (diferente do endereço de uma partida, que é do evento — ver `SECURITY.md`/`INTEGRATIONS.md`, "Dados trocados e PII"). Rate limit dedicado (`LocationSearch`, ver "Rate limit" abaixo). Reaproveita `IAddressGeocoder.GeocodeFreeTextAsync` (mesma implementação/`FakeAddressGeocoder` de `0006`).

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/matches/search-location` | `{ address }` — 3 a 200 caracteres após trim | `200 OK` `{ latitude, longitude }` | `400 ValidationProblemDetails` (endereço vazio/menos de 3/mais de 200 caracteres após trim — **0 chamadas ao geocodificador** nesse caso); `400 address-not-geocoded` (Google Maps devolveu `ZERO_RESULTS`, endereço não encontrado); `503 geocoding-unavailable` (falha do serviço); `429` rate limit; `401` (cabeçalho `Authorization` com token inválido/expirado, spec 0031); `403 email-not-verified` |

A coordenada devolvida não é persistida pelo back; o front a usa (arredondada a 3 casas decimais, ver `SECURITY.md`) como `lat`/`lng` na chamada seguinte a `GET /api/v1/matches`.

### Solicitar reserva (spec 0010, ADR 0013)

`POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations` — autenticado (policy `EmailVerified`), **sem corpo**; `userId` vem sempre do claim do JWT, nunca do body/rota. Sem rate limit dedicado (decisão P3: a unicidade do índice parcial e a idempotência já bloqueiam repetição; revisitável).

| Rota | Sucesso | Erros |
|---|---|---|
| `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations` | `201 Created` `{ reservationId, status }` — `status` = `"Confirmed"` (aprovação automática com vaga) ou `"Pending"` (manual; não consome vaga) | `401`; `403` e-mail não verificado; `404 match-not-found` (ids inexistentes ou que não se pertencem); `409 occurrence-closed` (partida/ocorrência cancelada ou já iniciada); `409 already-reserved` (reserva `Pending`/`Confirmed` do mesmo usuário; inclui o organizador, que já é reserva confirmada); `409 already-waitlisted` (o usuário já está na lista de espera; spec 0017, R7); `409 occurrence-full` (automático sem vaga; a espera é opt-in, em rota própria: ver "Lista de espera"); `422 age-not-allowed` (idade na data da ocorrência, fuso America/Sao_Paulo, fora de `minAge`/`maxAge`); `422 birth-date-required` (partida com faixa etária e usuário sem data de nascimento) |

Sob a trava da ocorrência (`FOR NO KEY UPDATE`), nos dois modos de aprovação (ver ADR 0013), refazem-se a abertura (partida/ocorrência ativas, início no futuro), o `ApprovalMode` e `MinAge`/`MaxAge`; a duplicidade fica com o índice único parcial (`23505` vira `already-reserved`) e a data de nascimento é lida antes da transação. Se o mesmo usuário disputa a última vaga em paralelo, a resposta é `already-reserved`, nunca `occurrence-full`.

### Revisar, cancelar, remover e listar reservas (spec 0011, ADR 0014)

Base: `/api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`. Todas autenticadas (policy `EmailVerified`; `401` sem token, `403 email-not-verified` sem e-mail verificado), **sem corpo** nas ações; `userId` sempre do claim. Sem rate limit dedicado. As ações respondem `200 OK` `{ reservationId, status }` com o novo status; erros como Problem Details (`https://fecha11.app/errors/<code>`).

| Rota | Quem | Sucesso | Efeito |
|---|---|---|---|
| `POST .../{reservationId}/approve` | organizador | `200` `status: "Confirmed"` | `Pending → Confirmed`; consome 1 vaga |
| `POST .../{reservationId}/reject` | organizador | `200` `status: "Rejected"` | `Pending → Rejected`; não toca o contador |
| `POST .../{reservationId}/cancel` | dono da reserva (inclui o organizador sobre a própria) | `200` `status: "Cancelled"` | `Pending`/`Confirmed → Cancelled`; de `Confirmed` devolve 1 vaga; repetir sobre reserva já `Cancelled` é `200` idempotente, sem tocar o contador |
| `POST .../{reservationId}/remove` | organizador, sobre reserva de **outro** usuário | `200` `status: "Removed"` | `Confirmed → Removed`; devolve 1 vaga |
| `GET .../?status=&page=&pageSize=` | organizador | `200` `{ items: [{ reservationId, displayName, status, createdAt, isOrganizer }], page, pageSize, hasNextPage }` | leitura pura, sem trava |

**Ordem das checagens (fixa, testada):**

- **Aprovar/rejeitar:** `404 reservation-not-found` (reserva inexistente ou de outra ocorrência/partida) → `403 not-organizer` → `409 reservation-not-pending` → `409 occurrence-closed` (partida cancelada ou ocorrência iniciada) → só ao aprovar: `422 age-not-allowed`/`422 birth-date-required` (faixa etária revalidada na data da ocorrência) → `409 occurrence-full` (sem vaga; a reserva continua `Pending`). Aprovar **não** confere o `ApprovalMode` atual da partida.
- **Cancelar:** `404` → `403 not-reservation-owner` → reserva já `Cancelled` é `200` idempotente (vale mesmo com a ocorrência fechada) → `Rejected`/`Removed` é `409 reservation-not-active` → `409 occurrence-closed`.
- **Remover:** `404` → `403 not-organizer` → reserva do próprio organizador `409 cannot-remove-organizer` (ele usa cancelar) → não `Confirmed` `409 reservation-not-confirmed` (para `Pending`, usar rejeitar) → `409 occurrence-closed`.
- **Listar:** `400` (`ValidationProblemDetails`) para `status` diferente de `Pending`/`Confirmed`/`Waitlisted` exatos (spec 0017) → `404 match-not-found` (ocorrência inexistente ou de outra partida) → `403 not-organizer`.

Cancelar e remover só valem com a ocorrência aberta (premissa P-A, vetável); a decisão de abertura e de estado é tomada sob o lock da ocorrência. Divergência de contador (`ConfirmedCount` já em 0 ao devolver vaga de uma reserva `Confirmed`) desfaz a operação e responde `500` (bug, não resposta de negócio).

**Lista (`GET`):** `status` padrão `Pending` (ausente ou vazio equivale a `Pending`; `Confirmed` lista os participantes; `Waitlisted` lista a fila de espera, spec 0017); ordenada por `createdAt` do pedido ascendente, desempate por `reservationId`. Paginação `page` (1-based) e `pageSize` (padrão 20, máximo 50), mesma normalização da listagem de partidas (inválido nunca é `400`), com `hasNextPage` e **sem** `totalCount`. `displayName` vem de `IUserDisplayNameLookup.GetDisplayNamesAsync` (uma consulta por página; `"Participante"` sem perfil ou nome); `isOrganizer` é `true` na reserva do organizador (o front não oferece remover nela). A leitura é permitida com a ocorrência fechada. Nunca e-mail, telefone, data de nascimento nem `userId`.

### Lista de espera (spec 0017, ADR 0018)

Base: `/api/v1/matches/{id}/occurrences/{occurrenceId}/reservations`. Todas autenticadas (policy `EmailVerified`); `userId` sempre do claim; **sem corpo**; sem rate limit dedicado. A espera é a reserva com status `Waitlisted` (sem entidade nova, sem migration) e **não consome vaga** (`confirmedCount` não muda ao entrar nem ao sair).

| Rota | Quem | Sucesso | Efeito |
|---|---|---|---|
| `POST .../waitlist` | usuário (qualquer modo de aprovação) | `201` `{ reservationId, status: "Waitlisted" }` | cria `Waitlisted`; só com a ocorrência lotada |
| `POST .../waitlist/{reservationId}/invite` | organizador | `200` `status: "Confirmed"` | `Waitlisted → Confirmed`; consome 1 vaga; a escolha é livre (não precisa ser o primeiro) |
| `POST .../waitlist/{reservationId}/leave` | dono da reserva | `200` `status: "Cancelled"` | `Waitlisted → Cancelled`; não toca o contador; vale mesmo com a ocorrência fechada |
| `GET .../?status=Waitlisted` | organizador | mesma forma da lista da 0011 | fila FIFO (`createdAt`, desempate por `reservationId`) |

**Problem types novos (409):** `already-waitlisted` (usuário já na fila), `seats-available` (há vaga: peça normalmente), `reservation-not-waitlisted` (a reserva não está mais na fila). Reaproveitados: `occurrence-closed`, `already-reserved`, `occurrence-full`, `not-organizer`, `not-reservation-owner`, `reservation-not-found`, `age-not-allowed`, `birth-date-required`.

**Ordem das checagens (fixa, testada):**

- **Entrar:** `404 match-not-found` → (sob o lock) `409 occurrence-closed` → `409 already-reserved` (`Pending`/`Confirmed`) → `409 already-waitlisted` → `422 age-not-allowed`/`birth-date-required` → `409 seats-available`.
- **Convidar:** `404 reservation-not-found` → `403 not-organizer` → (sob o lock) `409 reservation-not-waitlisted` → `409 occurrence-closed` → `422` idade/nascimento do convidado (ele continua na fila) → `409 occurrence-full` (sem vaga; ele continua na fila).
- **Sair:** `404 reservation-not-found` → `403 not-reservation-owner` → reserva já `Cancelled` é `200` idempotente → não `Waitlisted` `409 reservation-not-waitlisted` (se o convite ganhou a corrida, sair **não** cancela a vaga confirmada).

O `cancel` da 0011 **não** aceita `Waitlisted`: devolve `409 reservation-not-active`. Convidar não revalida o e-mail verificado do convidado nem o `ApprovalMode`. `GET /matches/{id}` devolve `myReservationStatus: "Waitlisted"` e `myReservationId` ao dono da espera (sem `address`, sem `lastOutcome`). A lista do organizador expõe só `displayName` (nunca e-mail, telefone, nascimento nem `userId`).

### Minhas Participações e Minhas Organizadas (spec 0012, ADR 0015)

Duas listas de leitura, só do próprio usuário. Autenticadas (policy `EmailVerified`): `401` sem token, `403 email-not-verified` sem e-mail verificado. `userId` vem sempre do claim do JWT; nenhum parâmetro o aceita, e cada consulta filtra por ele (reservas do usuário; partidas com `OrganizerId` do usuário). Sem rate limit dedicado. A unidade de cada item é a **ocorrência**. Campos em **PascalCase** nos valores de `section`, `status`, `reason`, `matchStatus` e `occurrenceStatus`; propriedades JSON em camelCase como no resto da API.

| Rota | Sucesso | Erros |
|---|---|---|
| `GET /api/v1/me/reservations?section=&page=&pageSize=` | `200` `{ items: [{ reservationId, status, reason, matchId, occurrenceId, matchName, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, isOrganizer, availableSlots, totalCapacity, confirmedCount }], page, pageSize, hasNextPage }` | `400` (`ValidationProblemDetails`) para `section` fora de `Confirmed`/`Pending`/`History`/`Cancelled` (comparação exata, maiúsculas e minúsculas); `401`; `403` |
| `GET /api/v1/me/matches?section=&page=&pageSize=` | `200` `{ items: [{ matchId, occurrenceId, name, sportCategoryId, startsAt, city, state, matchStatus, occurrenceStatus, totalCapacity, confirmedCount, availableSlots, pendingCount }], page, pageSize, hasNextPage }` | `400` para `section` fora de `Active`/`Past`; `401`; `403` |

**Regras comuns:** `section` ausente ou vazio usa o padrão (`Confirmed` em `/me/reservations`, `Active` em `/me/matches`). `page` (1-based, limitado a 10.000) e `pageSize` (padrão 20, máximo 50) são normalizados como em `GET /matches` e na lista da 0011. **Sem `totalCount`**; `hasNextPage` vem de `pageSize + 1` linhas. Seção vazia é `200` com `items: []`. Quem tem `Waitlisted` ativa numa ocorrência não vê em `Cancelled` desfecho terminal antigo (`Cancelled`/`Rejected`/`Removed`) dessa mesma ocorrência; a `Waitlisted` ativa em si não é listada. Ordem estável com desempate por id. `availableSlots = totalCapacity - confirmedCount`; `confirmedCount` inclui o organizador (como em toda a 0010). Os itens trazem só `city` e `state` do endereço: **nunca** `userId`, `organizerId`, nome de terceiros, rua, CEP, bairro nem coordenadas.

**`/me/reservations` (classificação em ordem de prioridade; cada reserva cai em uma seção; ADR 0015):** `Waitlisted` **ativa** é ignorada (a espera aparece na tela da partida; quem sai da fila vira `Cancelled` e aparece em `Cancelled` com `reason: Cancelled`, spec 0017; quem é convidado vira `Confirmed` e aparece em `Confirmed`); reserva `Rejected`/`Cancelled`/`Removed` vai para `Cancelled` com `reason` igual ao status; `Pending`/`Confirmed` de partida ou ocorrência cancelada vai para `Cancelled` com `reason: MatchCancelled` (premissa P-A); `Confirmed` de ocorrência aberta (partida e ocorrência `Active`, `StartsAt` no futuro) vai para `Confirmed`, e com `StartsAt <= agora` para `History`; `Pending` aberta vai para `Pending`, e `Pending` de ocorrência já passada vai para `Cancelled` com `reason: Expired` (P-B). Em `Cancelled` aparece só a reserva terminal mais recente de cada ocorrência, e nenhuma quando o usuário tem reserva ativa nela (P-F). Ordem: `Confirmed` e `Pending` por `startsAt` ascendente; `History` e `Cancelled` por `startsAt` descendente (desempate por `reservationId`). `reason` só é preenchido na seção `Cancelled` (`Cancelled|Rejected|Removed|MatchCancelled|Expired`). **Spec 0013 (P-6, ADR 0016):** reservas do organizador nas ocorrências da própria partida **não aparecem** aqui (ele as vê em `/me/matches`); por isso `isOrganizer` permanece no contrato, mas é sempre `false` (o `GET /matches/{id}` continua devolvendo `isOrganizer: true` ao organizador). Lê no máximo as 1.000 reservas mais recentes do usuário (ADR 0015).

**`/me/matches`:** `Active` = partida e ocorrência `Active` e `startsAt` no futuro, ordem `startsAt` ascendente; `Past` = partida ou ocorrência `Cancelled`, ou `startsAt <= agora`, ordem `startsAt` descendente. **`pendingCount`** (reservas `Pending` da ocorrência) só é calculado em `Active`; em `Past` vem sempre `0`. O card leva a `/matches/{id}` (onde está o painel do organizador da 0011); com `pendingCount > 0` o link usa `#pedidos`.

### Notificações in-app (spec 0018, ADR 0019)

Quatro rotas sob `/api/v1/me/notifications`, só do próprio usuário. Autenticadas (policy `EmailVerified`): `401` sem token, `403 email-not-verified` sem e-mail verificado. `userId` vem sempre do claim; nenhum parâmetro o aceita. Sem rate limit dedicado (como os demais `/me/*`). O rewrite `/api/v1/me/:path*` do front já cobre as rotas.

| Rota | Sucesso | Erros |
|---|---|---|
| `GET /api/v1/me/notifications?page=&pageSize=` | `200` `{ items: [{ id, type, text, link, createdAt, isRead }], unreadCount, page, pageSize, hasNextPage }` | `401`; `403` |
| `GET /api/v1/me/notifications/unread-count` | `200` `{ unreadCount }` (leve, para polling) | `401`; `403` |
| `POST /api/v1/me/notifications/{id}/read` | `204` (idempotente: repetir devolve `204` e mantém o primeiro `readAt`) | `401`; `403`; `404` para id inexistente **ou de outro usuário** (indistinguíveis; nada muda) |
| `POST /api/v1/me/notifications/read-all` | `204`; marca só as não lidas do próprio usuário | `401`; `403` |

**Paginação:** `page` (1-based, limitado a 10.000) e `pageSize` (padrão 20, máximo 50), normalizados como nas demais listas (inválido nunca é `400`); `hasNextPage` vem de ler `pageSize + 1` linhas; **sem `totalCount`**. Ordem: `createdAt` descendente, desempate por `id` descendente. `unreadCount` é o total de não lidas do usuário (não só da página). Paginação por offset: quem chega notificação nova entre duas páginas pode ver item repetido; o front deduplica por `id` (ADR 0011).

**Forma do item:** `text` (pt-BR) e `link` são **renderizados na leitura** a partir de um payload que guarda só ids (ADR 0019, P-1); o payload bruto e ids de terceiros nunca são devolvidos. Nomes vêm de `IUserDisplayNameLookup` ("Participante" sem perfil ou anonimizado) e partida/data de `IOccurrenceSummaryLookup` ("uma partida" se a ocorrência sumiu). `link` é sempre **relativo** (`/matches/{id}` com `?occurrenceId=...` quando há ocorrência; `#pedidos` no pedido de reserva) ou `null` (tipo desconhecido ou sem partida).

| `type` | Texto (exemplo) | Link |
|---|---|---|
| `ReservationRequested` | "{nome} pediu vaga em {partida}" | `/matches/{id}?occurrenceId={occ}#pedidos` |
| `ReservationApproved` | "Sua vaga em {partida} foi confirmada" | `/matches/{id}?occurrenceId={occ}` |
| `ReservationRejected` | "Seu pedido de vaga em {partida} não foi aceito" | idem |
| `ReservationCancelledByParticipant` | "{nome} cancelou a vaga em {partida}" | idem |
| `ReservationRemoved` | "Você foi removido de {partida}" | idem |
| `MatchUpdated` | "A partida {partida} foi atualizada" | idem (série: `/matches/{id}` sem `occurrenceId`) |
| `MatchCancelled` | "A partida {partida} foi cancelada" (série: "A série de {partida} foi cancelada ({N} datas)") | idem |
| `MatchReminder` | "{Partida} começa em breve" | idem |
| `WaitlistInvited` | "Abriu vaga em {partida}: você foi convidado" | idem |

`type` é string extensível; tipo desconhecido devolve "Você tem uma nova notificação" sem link.

**Quem gera as notificações:** nenhuma rota cria notificação. Elas nascem **dentro dos fluxos de reserva e de partida** (solicitar, aprovar, rejeitar, cancelar, remover e convidar em Reservations; editar e cancelar partida, ocorrência e série em Matches), na mesma transação do evento, e do job recorrente de lembrete. Regras de destinatário, ator e premissas P-2 a P-10 em `.adrs/0019-notificacoes-in-app-contrato-e-publicacao-transacional.md`.

**E-mail das notificações (spec 0019, ADR 0020):** não há rota nova de produção; o envio é do job recorrente `notification-emails`. **Endpoints de desenvolvimento, mapeados só em `Development` (inexistentes em `Production`, coberto por teste), sem autenticação:**

| Endpoint | Resposta | Uso |
|---|---|---|
| `GET /api/v1/dev/last-notification-email?to=<email>` | `200` `{ to, subject, html, text }` do último e-mail capturado pelo `FakeNotificationEmailSender`; `404` se não houver | E2E e conferência manual |
| `POST /api/v1/dev/run-notification-emails` | `204`; executa uma rodada de `SendNotificationEmailsJob` num escopo novo | E2E (não depender do minuto do recorrente) |

### Push no aparelho (spec 0020, ADR 0024)

Rotas autenticadas (`EmailVerified`), no prefixo `/api/v1/me/push` (já coberto pelo rewrite `/api/v1/me/*` do front):

| Rota | Corpo | Resposta |
|---|---|---|
| `GET /api/v1/me/push/public-key` | — | `200` `{ publicKey }` (chave pública VAPID, base64url) |
| `PUT /api/v1/me/push/subscription` | `{ endpoint, keys: { p256dh, auth } }` | `200`; upsert por `endpoint` (o mesmo navegador em outra conta troca de dono); teto de **10 assinaturas por usuário** (a mais antiga por `LastSeenAt` sai); `400 invalid-push-subscription` para endpoint fora da allowlist/`https`/porta 443/credencial na URL/IP, ou chaves malformadas (`p256dh` 65 bytes com prefixo `0x04`, `auth` 16 bytes); `429` com a política `PushSubscriptions` (`RateLimiting:PushSubscriptions:PermitLimit`, padrão 20) |
| `DELETE /api/v1/me/push/subscription` | `{ endpoint }` **no corpo** (nunca na query: o endpoint é segredo de capacidade) | `204` sempre (idempotente; só apaga assinatura do próprio usuário) |

O endpoint e as chaves nunca aparecem em resposta de erro nem em log. **Endpoints de desenvolvimento (só `Development`, `404` fora dele, coberto por teste):** `GET /api/v1/dev/last-push?userId=<guid>` (`200` com o último payload `{ title, body, url, tag }` capturado pelo `FakeWebPushSender` para as assinaturas desse usuário) e `POST /api/v1/dev/run-notification-pushes` (`204`; uma rodada de `SendNotificationPushesJob`).

## Avaliações do organizador (spec 0021, ADR 0025)

Rotas autenticadas (`EmailVerified`). **A nota entra na média pública do organizador; o comentário é privado** (só o organizador avaliado, sem o autor, e o próprio autor o leem). O `OrganizerId` nunca é exposto: a reputação aparece só como agregado na partida.

| Rota | Corpo | Resposta |
|---|---|---|
| `POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reviews` | `{ rating: 1..5 (inteiro), comment?: string ≤ 500 }` | `201` na primeira avaliação, `200` ao editar (mesma linha, `createdAt` preservado): `{ rating, comment, createdAt, canEditUntil }`. Política `ReviewMutations` (`429`). |
| `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/reviews/mine` | — | `200` `{ canReview, reason, review: { rating, comment, createdAt, canEditUntil, canEdit } \| null }`; nunca devolve a avaliação de outro usuário. |
| `GET /api/v1/me/reviews/received?page&pageSize` | — | `200` `{ items: [{ rating, comment, createdAt, matchName, occurrenceStartsAt }], page, pageSize, totalCount, average, hasNextPage }`; filtra pelo usuário do token, ordena por `createdAt` desc, `pageSize` ≤ 50, **sem autor**. |

**Ordem fixa de erros no `POST`:** `400 invalid-review` (nota fora de 1–5 ou não inteira; comentário > 500 após higienização) → `404 not-found` (ocorrência inexistente ou de outra partida, a mesma resposta) → `403 review-own-match` → `403 review-not-participant` (só reserva `Confirmed` avalia) → `409 review-occurrence-cancelled` → `409 review-occurrence-not-ended` (`EndsAt <= agora` libera) → `409 review-edit-window-closed` (edição até `createdAt + 7 dias`, exclusivo). Avaliações já feitas de partida cancelada continuam na média.

**Agregado:** `organizerRating: { average (1 casa, arredondado AwayFromZero), count } | null` em `GET /api/v1/matches/{id}` e em cada item de `GET /api/v1/matches`; **não** existe no preview anônimo, em `/me/matches` nem em `/me/reservations`. O comentário nunca aparece nesses payloads.

**Endpoint de desenvolvimento (só `Development`, `404` fora dele, coberto por teste):** `POST /api/v1/dev/occurrences/{id}/move-to-past` (`204`; início há 3 h e término há 1 h, para os E2E, já que criar partida passada é impossível).
## Estatísticas de jogador (spec 0022, ADR 0026)

`GET /api/v1/users/{id}/statistics` (`EmailVerified`; qualquer usuário verificado lê as de qualquer outro por id; no front, rewrite `/api/v1/users/*`). Resposta `200` com `Cache-Control: no-store`, **só agregados**:

`{ totalPlayed, byCategory: [{ id, count }], byLevel: [{ id, count }], organized, longestStreak }`

- **Unidades:** `totalPlayed`, `byCategory` e `byLevel` contam **jogos** (cada ocorrência); `organized` conta **partidas**. Listas ordenadas por `count` desc e `id` asc; vazias (e zeros) para quem não tem histórico.
- **Jogo:** reserva `Confirmed` em ocorrência com `EndsAt <= agora`, ocorrência e partida não canceladas (quem faltou também conta; não há controle de presença). Cancelar uma ocorrência já passada a tira do total de todos.
- **Organizada:** partida do usuário, não cancelada, com ao menos uma ocorrência encerrada e não cancelada (independe de reserva).
- **Sequência:** maior corrida de jogos consecutivos da mesma série; uma data encerrada em que o usuário não ficou `Confirmed` quebra a corrida; data cancelada é ignorada.
- **Erros:** `404 not-found` (usuário inexistente), `401`, `403` (e-mail não verificado), `429` (política `PlayerStatistics`, `RateLimiting:PlayerStatistics:PermitLimit`, padrão 30/min por usuário). A resposta nunca traz ids de partida/ocorrência/participante nem nomes.

**Endpoint de desenvolvimento (só `Development`, `404` fora dele, coberto por teste):** `POST /api/v1/dev/occurrences/{id}/move-to-past` (`204`; início há 3 h e término há 1 h, para os E2E; mesma rota da spec 0021).

## Emblemas (spec 0023, ADR 0027)

`GET /api/v1/me/badges` (`EmailVerified`; só o próprio usuário, sem leitura por id; no front, rewrite `/api/v1/me/*`). Resposta `200` com `Cache-Control: no-store`, o **catálogo inteiro** na ordem do servidor:

`{ items: [{ id, name, description, icon, unlocked, unlockedAt }] }` (`unlockedAt` é `null` enquanto bloqueado; `icon` é um emoji).

- **Efeito colateral idempotente:** a chamada avalia as estatísticas da spec 0022 e **concede** os emblemas já merecidos (é o gatilho "ao abrir o perfil"; não há job nem evento). Chamadas repetidas ou paralelas nunca duplicam (`INSERT … ON CONFLICT DO NOTHING` em transação) e só os emblemas realmente inseridos geram notificação.
- **Catálogo (8):** `FirstMatch` (1 jogo), `FiveMatches` (5), `TenMatches` (10), `TwentyFiveMatches` (25), `FirstOrganized` (1 partida organizada realizada), `FiveOrganized` (5), `Streak3` (3 jogos seguidos da mesma partida recorrente), `Streak10` (10). Critério: `métrica >= limite`, com as métricas `totalPlayed`, `organized` e `longestStreak` da spec 0022.
- **Permanente:** emblema desbloqueado nunca é revogado (cancelamento retroativo ou mudança de limite não o removem).
- **Notificação `BadgeUnlocked`:** **uma** por avaliação: com um emblema novo, "Você conquistou o emblema {nome}" (payload só com `badgeId`); com vários de uma vez, "Você conquistou {N} emblemas" (payload só com `badgeCount`). Link `/perfil`; o nome é resolvido na leitura pelo catálogo (`IBadgeCatalogLookup`). Feed, push ("Novo emblema") e e-mail ("Ver meus emblemas").
- **Erros:** `401`, `403` (e-mail não verificado), `429` (política `Badges`, `RateLimiting:Badges:PermitLimit`, padrão 30/min por usuário). A resposta nunca traz ids de usuário, partida ou ocorrência.

## Grupos de amigos (spec 0024, ADR 0028)

Todos `EmailVerified`; no front, rewrite `/api/v1/groups/:path*`. A API **nunca expõe o `userId` de outro usuário**: membros são identificados por um `memberId` opaco (`GroupMember.Id`). Respostas com `Cache-Control: no-store`.

- `POST /api/v1/groups` `{ name }` (2–60 caracteres, sem unicidade; fora disso `400 invalid-group`) → `201`; o criador vira membro `Creator`. Limite de 10 grupos criados por usuário (`409 group-limit-reached`).
- `GET /api/v1/groups` → grupos dos quais o usuário é membro. `GET /api/v1/groups/{id}` → nome, papel do chamador, membros `{ memberId, name, role }` e, **só para o criador**, convites pendentes.
- `DELETE /api/v1/groups/{id}` (criador) → `204`. `POST /api/v1/groups/{id}/leave` → `204`; criador sozinho exclui o grupo, criador com outros membros recebe `409 creator-cannot-leave`. `DELETE /api/v1/groups/{id}/members/{memberId}` (criador remove membro) → `204`.
- `POST /api/v1/groups/{id}/invitations` `{ query }` (só o criador): `query` é **e-mail exato** (se contém `@`) ou **nome completo exato**. Nome sem resultado → `404 user-not-found` (também para e-mail desconhecido ou conta não verificada); nome com mais de um candidato → `409 user-ambiguous` (peça o e-mail; sem lista de candidatos); `query` vazia → `400`; convidar a si mesmo → `400 cannot-invite-self`; já membro/convidado → `409 already-member`/`already-invited`; teto de 50 (membros + convites pendentes) → `409 group-full`. `DELETE /api/v1/groups/{id}/invitations/{memberId}` cancela.
- `GET /api/v1/groups/invitations` (convites pendentes do usuário) e `POST /api/v1/groups/{id}/invitations/accept` | `/decline` (`204`).
- **Erros comuns:** `404 group-not-found` para grupo inexistente, de que o usuário não é membro ou em que só tem convite; `403 not-group-creator` para membro fazendo ação de criador; `404 member-not-found`/`invitation-not-found` quando aplicável; `401`; `403` e-mail não verificado; `429` só nos convites (política `GroupInvites`, `RateLimiting:GroupInvites:PermitLimit`, padrão 5/min por usuário).
- **Notificações:** `GroupInvited` (ao convidado) e `GroupInviteAccepted` (ao criador); payload só com `groupId`, nome resolvido na leitura (fallback "um grupo"); links `/grupos` e `/grupos/{id}`. Uma notificação por par grupo+convidado (chave de deduplicação permanente: convidar de novo não renotifica, mas o convite aparece em "Meus convites").

### Convite de grupo a uma partida e filtro "minha turma" (spec 0025, ADR 0029)

- `POST /api/v1/matches/{id}/group-invites` `{ groupId }` (`EmailVerified`; rate limit `GroupMatchInvites`, `RateLimiting:GroupMatchInvites:PermitLimit`, padrão 5/min por usuário). Só o **organizador que é membro confirmado** do grupo. A reserva é criada para os membros confirmados (sem o organizador) na **próxima ocorrência aberta**, no modo da partida (`Confirmed` ou `Pending`). Uma transação por membro: um recusado nunca desfaz os outros. Resposta `200` sempre que as checagens passam, mesmo parcial: `{ invited: [{ memberId, name, status }], notInvited: [{ memberId, name, reason }] }`, `reason` ∈ `occurrence-full | not-eligible | already-reserved | already-waitlisted | declined | occurrence-closed`. Nunca `userId`, e-mail, idade nem data de nascimento; `not-eligible` cobre idade, data de nascimento ausente e e-mail não verificado.
- **Erros (nesta ordem):** `400 invalid-group-invite` (sem `groupId`), `404 match-not-found`, `403 not-organizer`, `404 group-not-found` (grupo inexistente ou chamador não é membro confirmado), `409 no-open-occurrence` (lotada não avança de data), `401`, `403` e-mail não verificado, `429`.
- **Reenviar é seguro** (vira `already-reserved`); quem cancelou a própria reserva nessa ocorrência não é reconvidado (`declined`).
- **Notificação `MatchGroupInvited`** só para o membro (ator: o organizador), com `reservationStatus` (`Confirmed`/`Pending`) no payload; o organizador não recebe `ReservationRequested` e o membro não recebe `ReservationApproved`. Link da partida.
- `GET /api/v1/matches?fromMyGroups=true` (valor exato `true`; qualquer outro é ignorado): só partidas de organizadores que dividem um grupo (confirmado) com o usuário, nunca as dele; sem grupos, página vazia. Cada item da listagem traz o booleano `fromMyGroups` (nunca o id do organizador). Sem nova ordenação.


### Chat da ocorrência (spec 0026, ADR 0030)

- `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/chat?after=&before=&limit=` (`EmailVerified`; rate limit `ChatReads`, `RateLimiting:ChatReads:PermitLimit`, padrão 60/min por usuário) e `POST` na mesma rota `{ text }` (rate limit `ChatMessages`, `RateLimiting:ChatMessages:PermitLimit`, padrão 20/min). Só **o organizador e o participante `Confirmed`** da ocorrência leem e escrevem.
- **Leitura:** sem cursor devolve as últimas 50 em ordem crescente; `after` devolve até 100 mais novas (polling); `before` devolve até 50 mais antigas; `after` e `before` juntos → `400 invalid-cursor`; `limit` padrão 50, máximo 100. Resposta `{ items: [{ id, authorName, isMine, text, createdAt }], canWrite, hasMore }`, `Cache-Control: no-store`. `text` nulo = mensagem removida. **Nunca** devolve o `userId` do autor (só o nome de exibição; sem nome, "Participante"). Abrir o chat zera o aviso agregado (efeito colateral do GET; ver SECURITY).
- **Envio:** `201` com o item criado. Texto higienizado (quebras `\n`, sem controles nem caracteres de formato Unicode, 3+ quebras viram 2, aparado) e de 1 a 2000 caracteres.
- **Erros (nesta ordem):** `404 chat-not-found` (ocorrência inexistente, de outra partida ou chamador sem acesso, incluindo `Pending`/`Waitlisted`: resposta idêntica), `409 chat-closed` (ocorrência/partida cancelada ou `now >= EndsAt`: só leitura; vem antes da validação do conteúdo), `400 invalid-message`, `401`, `403` e-mail não verificado, `429`.
- **Notificação `MatchChatMessages`** (só feed e push, **sem e-mail**; link `/matches/{id}?occurrenceId={occ}#chat`): um aviso por destinatário até ele abrir o chat; não carrega texto nem autor.

### Mensagens diretas (spec 0027, ADR 0031)

Base `/api/v1/conversations` (`EmailVerified`; todas as respostas com `Cache-Control: no-store` na leitura). Nenhuma resposta traz `userId`; o interlocutor é só o nome de exibição.

- `POST /api/v1/conversations` — inicia ou reabre (idempotente, sempre `200 { id, counterpartName }`). Corpo por contexto compartilhado: `{ kind: "MatchOrganizer", matchId }`, `{ kind: "GroupMember", groupId, memberId }` ou `{ kind: "MatchParticipant", matchId, reservationId }`. Rate limit `DmActions` (`RateLimiting:DmActions:PermitLimit`, 10/min). Erros: `400 invalid-target`, `400 cannot-message-self`, `404 target-not-found` (uniforme para qualquer outra falha de contexto).
- `GET /api/v1/conversations` — lista (até 50, mais recente primeiro): `{ items: [{ id, counterpartName, lastMessageAt, preview (≤80), unread, blockedByMe }] }`. Conversa vazia só aparece para quem a iniciou. Rate limit `DmReads` (60/min).
- `GET /api/v1/conversations/{id}/messages?after=&before=&limit=` — mesmo contrato de cursor do chat (`400 invalid-cursor`); resposta `{ counterpartName, blockedByMe, canWrite, items: [{ id, isMine, text, createdAt }], hasMore }`; `text` nulo = removida. `canWrite = !blockedByMe` (o bloqueio feito pela outra pessoa **nunca** aparece). Abrir zera o aviso agregado (efeito colateral do GET). `404 conversation-not-found` para quem não é parte. Rate limit `DmReads`.
- `POST /api/v1/conversations/{id}/messages { text }` — `201`. Rate limit `DmMessages` (20/min). Ordem dos erros: `404 conversation-not-found`, `409 blocked-by-me`, `409 message-not-sent` (a outra pessoa bloqueou; genérico), `400 invalid-message` (1–2000).
- `PUT|DELETE /api/v1/conversations/{id}/block` — bloqueia/desbloqueia (`204`, idempotente; `DmActions`).
- `POST /api/v1/conversations/{id}/report { reason? }` — `201` (criada) ou `200` (já denunciada nas últimas 24 h); corpo `{ received: true }`; motivo ≤ 500 (`400 invalid-report`); guarda as últimas ≤ 20 mensagens como evidência.
- **Notificação `DirectMessage`** (feed e push, **sem e-mail**; link `/mensagens/{id}`): uma por conversa até a pessoa abri-la; sem texto nem autor no payload.

### Pagamento manual por ocorrência (spec 0028, ADR 0032)

O Fecha11 não processa dinheiro: o organizador só registra o que combinou fora do app. Nenhuma resposta traz `userId`.

- `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/{reservationId}/payment-status` — corpo `{ "status": "Paid" | "Pending" }` (`EmailVerified`; idempotente; `200 { reservationId, paymentStatus }`). Só o organizador. Ordem dos erros: `400` (status inválido), `404 reservation-not-found` (ocorrência/reserva inexistente ou de outra ocorrência), `403 not-organizer`, `409 occurrence-cancelled` (partida ou data cancelada; depois do jogo ainda pode marcar), `409 payment-not-applicable` (partida gratuita ou reserva do organizador), `409 reservation-not-confirmed`. Não altera `UpdatedAt` da reserva e não notifica ninguém.
- `GET /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations/payment-summary` — só o organizador: `{ applicable, pricePerParticipant, paidCount, pendingCount, amountPaid, amountPending }` (valores = quantidade × preço atual da partida; `applicable:false` e zeros em partida gratuita). Consultável mesmo com a partida cancelada. `403`/`404` como a lista.
- `GET .../reservations?status=Confirmed` ganha `paymentStatus` por item (`Pending`/`Paid`; `null` para o organizador, partida gratuita e demais status).
- `GET /api/v1/matches/{id}` ganha `myPaymentStatus` (`Pending`/`Paid`) **só** para o dono de reserva `Confirmed` em partida paga; `null` para os demais (organizador e partida gratuita inclusos).

**Problem Details (RFC 7807)** (sugestão aprovada). Exemplo de forma:
### Assinatura do organizador (spec 0029, ADR 0033)

Só vale com a cobrança ligada (`Billing:Provider` diferente de `None`); em produção, até existir um meio real de pagar, fica **desligada**: `enabled:false`, sem limite e sem destaque. Nenhuma resposta traz ids do gateway nem `userId`.

- `GET /api/v1/me/subscription` (`EmailVerified`) — `{ enabled, status (none|active|pastdue|ended), entitled, cancelAtPeriodEnd, currentPeriodEnd, freeMatchLimit, planPriceLabel }`. `entitled` = assinatura vigente (até o fim do período pago; sem cancelamento pedido, mais a carência `Billing:GraceDays`, padrão 3 dias).
- `POST /api/v1/me/subscription/checkout` — `200 { checkoutUrl }`; `409 already-subscribed` com o direito em vigor; `503 billing-unavailable` com a cobrança desligada (`SubscriptionActions`).
- `POST /api/v1/me/subscription/cancel` — `204` (idempotente; cancela ao fim do período pago, benefício mantido até lá); `409 no-active-subscription`; `503 billing-unavailable`.
- `POST /api/v1/billing/webhook` — **anônimo**, do gateway: cabeçalho `X-Billing-Signature: t=<unix>,v1=<hex>` (HMAC-SHA256 de `"<t>.<corpo bruto>"`, tolerância de 5 min), corpo ≤ 64 KB (`413`), `400 invalid-signature`, `404` com a cobrança desligada. Evento desconhecido, repetido ou de assinatura que o gateway não conhece → `200` sem efeito. O estado vem sempre de `GetSubscriptionAsync` no gateway, nunca do corpo. Limitado por IP (`BillingWebhook`).
- `POST /api/v1/dev/billing/complete-checkout` — **só em Development com `Billing:Provider=Fake`**: conclui o checkout simulado do usuário autenticado alimentando o mesmo handler do webhook.
- `POST /api/v1/matches` ganha `409 match-limit-reached`: com a cobrança ligada, quem não tem direito ao benefício só pode ter **3** partidas ativas (com ao menos uma ocorrência futura não cancelada; série conta como 1); só bloqueia criar (a contagem é sob trava advisory por organizador).
- `GET /api/v1/matches` ganha `isFeatured` por item (`true` para organizador com assinatura vigente): esses vêm **primeiro dentro da ordenação escolhida**; `totalCount` não muda; sempre `false` com a cobrança desligada.
- **Notificação `SubscriptionPaymentFailed`** (feed e push, **sem e-mail**; link `/assinatura`): quando a assinatura acaba por falha de pagamento.


```json
{
  "type": "https://fecha11.app/errors/occurrence-full",
  "title": "Partida lotada",
  "status": 409,
  "detail": "As vagas dessa partida acabaram."
}
```

## Paginação

- **Decidido (spec 0007, `.adrs/0011-paginacao-offset-limit.md`, status `aceito`):** offset/limit em `GET /api/v1/matches` — `page` (1-based) e `pageSize` na query string; resposta traz `page`, `pageSize`, `totalCount` e `hasNextPage`. Valores inválidos (`page`/`pageSize` ≤ 0, não numérico, `pageSize` > 50) são normalizados para o default/teto, nunca `400` (rota de leitura sem efeito colateral). Default `page=1`/`pageSize=20`, teto de `pageSize=50`. Pendente de confirmação explícita do responsável (reversível, já era a recomendação deste documento antes da spec existir — não bloqueia). **Reaproveitada pela spec 0008 (implementada):** trocar qualquer filtro/raio/localização/ordenação reinicia a paginação a partir da página 1 (decisão de front, `web/app/explorar/page.tsx`), nunca "carrega mais" misturando conjuntos de resultado diferentes.

## Idempotência

- Solicitar reserva duas vezes para a mesma ocorrência não cria duas reservas (regra de negócio, `BUSINESS.md`): **implementado (spec 0010)** — a segunda chamada devolve `409 already-reserved` (índice único parcial + checagem sob a trava), nunca um estado inconsistente; o front trata `already-reserved` num retry como sucesso e recarrega os detalhes.
- **Spec 0011:** aprovar/rejeitar/remover a mesma reserva duas vezes não altera o estado além da primeira aplicação: a segunda devolve `409` do estado (`reservation-not-pending`/`reservation-not-confirmed`), nunca um estado inconsistente nem um `500` de concorrência (a transição é condicional ao status esperado, sob o lock). **Spec 0017:** entrar duas vezes na espera devolve `409 already-waitlisted` (checagem sob o lock; sem `500`), convidar/sair de reserva que não está na fila devolve `409 reservation-not-waitlisted`, e `leave` repetido devolve `200`. **Cancelar** é idempotente de fato: repetir sobre reserva `Cancelled` devolve `200` sem tocar o contador; dois cancelamentos simultâneos da mesma reserva `Confirmed` devolvem `200` e decrementam uma vez só.

## Rate limit

- **Decidido e implementado (spec 0003):** duas policies de rate limit (`RateLimiterPolicyNames`), configuráveis via `appsettings` (`RateLimiting:AuthEndpoints:PermitLimit`, `RateLimiting:SessionMaintenance:PermitLimit`), com `appsettings.Development.json` sobrescrevendo para valores mais altos (ajustáveis sem redeploy de código):
  - `AuthEndpoints` (sensível a força bruta): `register`, `login`, `confirm-email`, `resend-verification`, `forgot-password`, `reset-password`, `change-password` (spec 0004 — os 3 novos ficam nessa policy, não na `SessionMaintenance`, porque todos verificam ou trocam uma credencial).
  - `SessionMaintenance` (mais generosa, para não penalizar um recarregamento legítimo da página): `refresh`, `logout`, `me`.
  - `MatchMutations` (spec 0006, módulo Matches — própria, não estende as policies do módulo Identity, para não violar a regra de dependência entre módulos): `POST`/`PATCH /api/v1/matches`, configurável via `RateLimiting:MatchMutations:PermitLimit`. Protege a cota paga do Google Maps Geocoding API, chamada a cada requisição bem-sucedida de validação nesses dois endpoints; `cancel` não tem policy porque não chama o Google. **Spec 0014:** a policy também protege `PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}` e `PATCH /api/v1/matches/{id}/series` (podem geocodificar); `POST .../occurrences/{occurrenceId}/cancel` e `POST .../series/cancel` não têm policy.
  - `LocationSearch` (spec 0008, módulo Matches — própria pelo mesmo motivo de `MatchMutations`): `POST /api/v1/matches/search-location`, configurável via `RateLimiting:LocationSearch:PermitLimit`. Protege a mesma cota paga do Google Maps Geocoding API, com orçamento próprio para não disputar com criação/edição de partida. **Particionada por usuário autenticado** (`ClaimTypes.NameIdentifier`), com **IP como fallback** só se o claim faltar — diferente de `MatchMutations` (particionada só por IP): evita que uma operadora de celular com CGNAT (muitos usuários atrás do mesmo IP) penalize todo mundo junto. `GET /api/v1/matches` (sem geocodificação) não tem limite para o logado (mesmo raciocínio de 0007); para o anônimo vale `PublicMatchList` (spec 0031, 60/min por IP).
  - `ImageUploads` / `PlaceLookups` / `PlaceImage` (spec 0015, módulo Matches), por **usuário** autenticado (IP só de fallback), janela de 1 min, configuráveis via `RateLimiting:ImageUploads:PermitLimit` (10), `RateLimiting:PlaceLookups:PermitLimit` (10) e `RateLimiting:PlaceImage:PermitLimit` (60): `POST`/`DELETE .../image` (processa imagem e escreve no storage), `place-lookup` e `PUT .../image/place` (chamam a Places API, paga) e `GET .../place-image` (idem, nos detalhes).
  - `PublicMatchList` (spec 0031, módulo Matches): `GET /api/v1/matches`, configurável via `RateLimiting:PublicMatchList:PermitLimit` (default `60`; `appsettings.Development.json` usa `1000`). Janela fixa de 1 min **por IP, só para requisições não autenticadas**: com identidade válida (`User.Identity.IsAuthenticated`) não há limite; qualquer outro caso sem identidade, inclusive token inválido/expirado (que depois responde `401` na ação), consome a cota do IP. Excedido: `429`. Limite por IP é burlável se o `X-Forwarded-For` puder ser forjado (ver `SECURITY.md`).
  - `MatchPreview` (spec 0009, módulo Matches — própria pelo mesmo motivo): `GET /api/v1/matches/{id}/preview`, **anônimo**, particionada por IP (sem usuário autenticado), janela de 1 min, configurável via `RateLimiting:MatchPreview:PermitLimit` (default `300`; `appsettings.Development.json` usa `1000`). Generosa de propósito: quem chama é o servidor do Next (um IP só, sem repasse do IP do bot) e o fetch é cacheado; protege o back de abuso direto, não é controle por bot. Excedido: `429` Problem Details.
- Criação de reserva (spec 0010): decisão explícita de **não** ter rate limit dedicado — a unicidade (índice único parcial) e a idempotência já bloqueiam repetição, e o endpoint não chama serviço externo pago. Revisitável quando houver uma política geral de rate limit para CRUD autenticado.
- `GET`/`PUT /api/v1/me/profile` e `GET`/`PUT /api/v1/me/preferences` (spec 0005): decisão explícita de **não** ter rate limit — não são sensíveis a força bruta (o próprio usuário editando os próprios dados, sem tentativa de adivinhar credencial ou segredo de terceiro); revisitável quando houver uma política geral de rate limit para CRUD autenticado.

## Contrato de eventos/webhooks

Não há webhooks expostos a terceiros no MVP. Eventos de domínio internos (ex.: `ReservaConfirmada`, `VagaLiberada`) circulam só dentro do monólito, entre módulos, via contratos públicos (ver `ARCHITECTURE.md`) — não são expostos como API pública. **Spec 0018:** a publicação interna é o contrato `INotificationPublisher` (`src/Shared/Contracts/Notifications`), que grava a linha de `Notification` na mesma transação do evento (ADR 0019); não há mediator nem evento de domínio genérico.

## Documentação publicada

OpenAPI/Swagger será publicado pelo próprio back-end ASP.NET Core quando o projeto existir; este documento registra as convenções que o Swagger deve refletir, não o substitui.

## Decisões e premissas

| Item | Estado | Origem | Impacto | Dono (se pendente) |
|---|---|---|---|---|
| REST, `/api/v1`, Problem Details, kebab-case em inglês | sugestão aprovada | Rodada de fechamento de arquitetura, 2026-12-04 | Contrato de toda a API | — |
| Esquema de sessão (JWT de acesso + refresh rotativo via rewrite do Next.js) | decidido e implementado | Spec 0003, ADR 0009, 2026-12-06 | Afeta front-end e armazenamento de token | — |
| Estratégia de paginação | aceito (offset/limit) | Spec 0007, `.adrs/0011-paginacao-offset-limit.md`, 2026-12-07 | Afeta `GET /api/v1/matches`, reaproveitada pela spec 0008 | — (ADR 0011 aceito em 2026-12-11) |
| Coordenada aproximada (2 casas) e `distanceKm` com 1 casa na listagem, para o pin do mapa | decidido e implementado (ADR 0022 `proposto`) | Spec `0016-interactive-map`, Bruno Silva (B1, opção A), 2026-12-11 | `latitude`/`longitude` novos em `GET /api/v1/matches`; `SECURITY.md` ganha a exceção da listagem; o risco residual de trilateração é mantido (igual ao detalhe) | — |
| Capa da partida (`POST`/`DELETE .../image`, `place-lookup`, `PUT .../image/place`, `GET .../place-image`), 5 MB, JPEG/PNG/WebP, EXIF removido, `selectionToken` e compare-and-set, rate limits `ImageUploads`/`PlaceLookups`/`PlaceImage` | decidido e implementado (ADR 0023 aceito) | Spec `0015-match-image-upload`, Bruno Silva, 2026-12-12 | `coverImageUrl` passa a ter fonte real; detalhes ganham `coverImageSource` | Bruno (bucket, teto do Google) |
| Limites numéricos de rate limit (login/sessão) | decidido e implementado | Spec 0003, 2026-12-06 — configurável via `appsettings`, não é mais uma constante | Baixo | — |
| Detalhes da partida (`GET /api/v1/matches/{id}`, `410 match-cancelled`) e preview anônimo para Open Graph (`GET /api/v1/matches/{id}/preview`, rate limit `MatchPreview`) | decidido e implementado | Spec `0009-match-details`, ADR 0012 (aceito), 2026-12-07 | Única rota anônima do controller de partidas; só 4 campos | — (ADR aceito) |
| Descoberta por localização/filtros/ordenação (`lat`/`lng`/`radiusKm`, filtros R5–R10, `sortBy`, `POST /api/v1/matches/search-location`, rate limit `LocationSearch`) | decidido e implementado | Spec `0008-location-discovery-filters`, 2026-12-07 | Estende `GET /api/v1/matches` e adiciona o endpoint de geocodificação de busca manual | — |
| Solicitar reserva (`POST .../reservations`), erros `occurrence-closed`/`already-reserved`/`occurrence-full`/`age-not-allowed`/`birth-date-required`, `409 capacity-below-confirmed`/`match-frozen` no `PATCH`, sem rate limit dedicado; `capacity-exceeded` do exemplo renomeado para `occurrence-full` | decidido e implementado; ADR 0013 aceito | Spec `0010-reservation-request-auto-approval-capacity`, 2026-12-07 | Contrato de reservas; `availableSlots` real | — (ADR aceito) |
| Aprovar/rejeitar/cancelar/remover reserva e listar solicitações (`POST .../approve|reject|cancel|remove`, `GET .../reservations`), erros `reservation-not-found`/`reservation-not-pending`/`reservation-not-active`/`reservation-not-confirmed`/`not-reservation-owner`/`cannot-remove-organizer`, paginação `page`/`pageSize` máx. 50, novos campos de detalhes `myReservationId`/`isOrganizer`/`myLastOutcome`, sem rate limit dedicado | decidido e implementado; ADR 0014 aceito | Spec `0011-reservation-manual-review-cancellation`, 2026-12-07 | Contrato do ciclo de vida da reserva; `page`/`pageSize` em vez de `offset`/`limit` do texto da spec; premissas P-A/P-B/P-E vetáveis | — (ADR aceito) |
| Minhas Participações e Minhas Organizadas (`GET /api/v1/me/reservations?section=`, `GET /api/v1/me/matches?section=`), `section` em PascalCase exato, sem `totalCount`, `pendingCount` só em `Active`, sem dados de terceiros | decidido e implementado (ADR 0015 aceito) | Spec `0012-my-matches`, 2026-12-10 | Contrato das duas listas e da tela `/minhas-partidas`; premissas vetáveis P-A/P-B/P-C/P-F no ADR | Bruno (confirmação das premissas) |
| Recorrência na criação (`recurrenceType`/`recurrenceEndDate`/`recurrenceCount`, 2 a 52 ocorrências), `occurrenceId` em detalhes/preview (`404` se inválido), `occurrences`/`occurrenceCount` nas respostas, `409 series-not-supported` em `PATCH`/`cancel` de série (ordem `404` → `403` → `409`; **renomeado para `series-scope-required` pela spec 0014**), `/me/reservations` sem reservas do organizador nas próprias ocorrências | decidido e implementado, ADR 0016 (aceito) | Spec `0013-match-recurrence-creation`, 2026-12-10 (premissas P-1 a P-7, vetáveis no ADR) | Aditivo: partida única inalterada; edição/cancelamento de série entregues na 0014 | Bruno (confirmação não bloqueante) |
| Editar/cancelar por ocorrência e por série (`PATCH`/`POST` em `/occurrences/{occurrenceId}` e `/series`, `?dryRun=`), `series-scope-required` (substitui `series-not-supported`), `occurrence-cancelled`, `no-future-occurrences`, `concurrent-modification`, `match-frozen` com `blockingOccurrences`, resultado por campo (`appliedFields`/`skipped`), `occurrenceStatus` nos detalhes, preview `404` para data cancelada, `MatchMutations` nos dois `PATCH` | decidido e implementado (código e testes concluídos; em implementação até o commit/PR); ADR 0017 aceito | Spec `0014-match-occurrence-independent-editing`, 2026-12-11 (B1 opção A decidida pelo responsável; premissas P-2 a P-8 vetáveis no ADR) | Desvio do texto literal de R3: campo congelado do `Match` com terceiro confirmado recusa a série inteira; sem override por ocorrência (spec futura) | Bruno (aceite do ADR) |
| E-mail das notificações: sem rota de produção; `GET /api/v1/dev/last-notification-email` e `POST /api/v1/dev/run-notification-emails` só em `Development` | decidido e implementado (ADR 0020 aceito) | Spec `0019-email-notifications`, 2026-12-11 | Rotas de dev nunca em produção | Bruno |
| Notificações in-app (`GET /api/v1/me/notifications`, `GET .../unread-count`, `POST .../{id}/read`, `POST .../read-all`), `404` uniforme para notificação de outro usuário, `text`/`link` renderizados na leitura, sem `totalCount`, sem rate limit dedicado | decidido e implementado (código e testes concluídos; em implementação até o commit/PR); ADR 0019 aceito | Spec `0018-in-app-notifications`, 2026-12-11 (premissas P-1 a P-10 vetáveis no ADR) | Contrato do feed e do sino; desvio P-1 da letra da spec (texto/link na leitura) | Bruno (aceite do ADR) |
