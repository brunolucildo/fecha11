# Plano — User profile & preferences

- **Status:** concluído — todas as fatias implementadas e verificadas, gates 1–6 verdes, `.docs/API.md`/`.docs/DATA.md` atualizados, sem ADR novo; falta só commit/push e, com a iteração contínua "não", a confirmação do usuário para abrir o PR
- **Slug:** user-profile-preferences
- **Spec:** `.specs/0005-user-profile-preferences.md`
- **Data:** 2026-12-06
- **Revisado por:** Advisor (Opus), 2026-12-06 — 8 achados "Importante" incorporados (FK movida para dentro do módulo Users; R1 não inclui e-mail; wiring de controller/DI/rewrite explicitado; arrays de preferência como texto; `PhotoUrl` somente leitura; limites/normalização de campo; `displayName` exposto desde já; teste de "nunca logar" PII); nenhuma pendência bloqueante.

## Contexto

Após se cadastrar e verificar o e-mail (specs 0002/0003/0004), o usuário tem um `UserProfile` com só `FullName` (módulo Users, criado automaticamente por `UserProfileInitializer`). Esta spec expande esse perfil com os demais dados pessoais e cria `UserPreference` (preferências esportivas), ambos editáveis pelo próprio usuário via uma tela de "Perfil" no front. Nenhum outro módulo consome esses dados ainda — `SportCategory`/`CompetitionLevel` como entidades reais nascem só na spec 0006 (Matches), e o "nome de exibição" (R6) só será usado publicamente a partir de 0006/0009.

## Objetivo

Usuário autenticado consegue ver e editar seu próprio perfil (foto placeholder, data de nascimento, telefone, endereço, cidade/estado/CEP) e suas preferências esportivas (categorias, níveis, faixa etária, distância máxima, dias/horários disponíveis), com validação de campos e sem nenhum dado sensível exposto fora do próprio usuário.

## Não-objetivos

- Upload de foto real (Supabase Storage) — placeholder/avatar padrão por enquanto (premissa confirmada na spec, P1 cobre upload real).
- Exclusão de conta / anonimização — P1/P2.
- Uso das preferências em filtros de descoberta — spec 0008.
- Qualquer entidade `SportCategory`/`CompetitionLevel` compartilhada — nasce na spec 0006 (ver "Decisões e premissas").
- Edição de `FullName`/e-mail nesta tela — não listados em "O que fazer" da spec como campo a expandir; ficam como estão desde a spec 0002.
- Rate limiting nos novos endpoints — não são alvo de força bruta (mesmo padrão já aceito para criação de reserva, `SECURITY.md`); decisão revisitável quando houver uma política geral de rate limit para CRUD autenticado.

## Usuários e permissões

- Usuário autenticado (policy `EmailVerified`, reaproveitada sem alteração) só vê/edita o **próprio** perfil e preferências — identificado pelo claim `ClaimTypes.NameIdentifier` do JWT (mesmo claim que `JwtTokenGenerator` já inclui; o módulo Users lê o claim diretamente, sem referenciar `ApplicationUser`/módulo Identity — ADR 0007).
- Nenhuma rota pública (sem autenticação) expõe `UserProfile`/`UserPreference` nesta spec.

## Fluxos e estados

- **Caminho feliz:** abre "Perfil" → vê dados atuais (profile + preferences) → edita um campo → salva → vê confirmação, valor persiste.
- **Vazio:** perfil recém-criado mostra só nome/e-mail; demais campos vazios/placeholder, preferências vazias.
- **Carregando:** tela mostra estado de carregamento ao buscar/salvar (padrão já usado em `/perfil` e `/perfil/senha`).
- **Erro:** validação de campo falha com mensagem específica (Problem Details `400`/`ValidationProblemDetails`); falha de rede mostra erro sem perder o que o usuário digitou (mesmo padrão de `trocar-senha-form`).
- **Cancelamento/retry:** usuário pode descartar edição e recarregar os valores salvos (recarregar a seção via novo `GET`).

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1 | Ver o próprio perfil | Must | Given usuário autenticado, When `GET /api/v1/me/profile`, Then recebe os próprios dados (nome, nome de exibição, foto — placeholder, data de nascimento, telefone, endereço, cidade/estado/CEP). **E-mail não vem deste endpoint** (o módulo Users não pode ler `ApplicationUser.Email`, ADR 0007/0008, e o JWT não carrega e-mail): o front compõe com `GET /api/v1/auth/me` (já existente, `{id,email}`), que já é chamado no carregamento da sessão |
| R2 | Editar dados de perfil | Must | Given usuário autenticado, When `PUT /api/v1/me/profile` com valores válidos, Then persiste e `GET` subsequente reflete o novo valor |
| R3 | Validação de campos | Must | Given CEP mal formatado ou data de nascimento no futuro, When `PUT /api/v1/me/profile`, Then `400` com mensagem específica por campo, nada é persistido |
| R4 | Ver e editar preferências | Must | Given usuário autenticado, When `GET`/`PUT /api/v1/me/preferences`, Then os valores (categorias, níveis, faixa etária, distância, dias, horários) são lidos/persistidos |
| R5 | Dados sensíveis nunca públicos por padrão | Must | Given qualquer endpoint desta spec, Then só o próprio usuário autenticado lê seus dados (claim do token, sem parâmetro de outro `userId` em nenhuma rota); nenhum DTO de retorno desta spec é reaproveitável por um endpoint público futuro sem revisão explícita (nota de código) |
| R6 | Nome de exibição derivado do nome completo | Must | Given `FullName` = "Rafael Mendes", Then nome de exibição = "Rafael M." (primeiro nome + inicial do último sobrenome); `FullName` de uma só palavra retorna como está; nome com espaços extras/nas pontas e iniciais acentuadas ("Érica Ávila" → "Érica Á.") tratados corretamente. Exposto desde já em `ProfileResponse.displayName` (não só testado isoladamente), para a spec 0006/0009 (que precisa dele para "Organizado por") ter uma verificação ponta a ponta; quando 0006 existir, ela expõe isso por um contrato em `Fecha11.Shared` — não referencia `Users.Application` diretamente |

## Contratos de dados

**`UserProfile`** (expande a tabela existente, módulo Users, migration de expansão):

| Campo | Tipo | Obrigatório | Observação |
|---|---|---|---|
| `Id` | `Guid` | — (já existe) | mesmo Guid do `ApplicationUser` |
| `FullName` | `string` | — (já existe) | não editável nesta spec |
| `PhotoUrl` | `string?` | Não | **somente leitura nesta spec** — sempre `null` (nunca aceito no `PUT`; aceitar URL arbitrária sem upload abriria pixel de rastreio/conteúdo misto). Front mostra avatar placeholder quando `null` |
| `BirthDate` | `DateOnly?` | Não | nulo permitido; se presente, não pode ser no futuro (comparado no fuso `America/Sao_Paulo`, não UTC) nem anterior a 1900 (limite de sanidade, não regra de negócio) |
| `Phone` | `string?` | Não, `HasMaxLength(20)` | normalizado e gravado só com dígitos (DDD + número, 10–11 dígitos); formatação é responsabilidade do front |
| `AddressStreet` | `string?` | Não, `HasMaxLength(200)` | endereço residencial (linha livre) |
| `AddressCity` | `string?` | Não, `HasMaxLength(100)` | |
| `AddressState` | `string?` | Não, `HasMaxLength(2)` | UF, validada contra a lista fechada das 27 (26 estados + DF) |
| `AddressZipCode` | `string?` | Não, `HasMaxLength(8)` | CEP, normalizado e gravado só com 8 dígitos (`00000-000` aceito na entrada, hífen removido) |

Todos os campos novos são **anuláveis** (nota de risco da própria spec — facilita a futura anonimização de conta, P1/P2, sem migration nova). Semântica do `PUT`: substituição completa do conjunto de campos editáveis — enviar um campo como `null` explicitamente limpa o valor salvo (não é "campo omitido mantém o valor antigo"); o DTO de request não inclui `fullName`/`photoUrl`/`email` (não editáveis aqui).

**`UserPreference`** (entidade nova, módulo Users, mesma relação 1–1 por `Id` compartilhado que `UserProfile`):

| Campo | Tipo | Observação |
|---|---|---|
| `Id` | `Guid` | mesmo Guid do `ApplicationUser`, `ValueGeneratedNever` |
| `PreferredSportCategories` | `List<SportCategory>` | enum **local ao módulo Users** (`Futsal`, `Society`, `Campo`) — não é a futura entidade `SportCategory` do módulo Matches (spec 0006); ver "Decisões e premissas" |
| `PreferredCompetitionLevels` | `List<CompetitionLevel>` | enum local (`Recreativo`, `Rachao`, `Campeonato`) — mesma ressalva |
| `MinPreferredAge` | `int?` | faixa etária preferida (nulo = sem preferência); limite de sanidade 0–120 se presente |
| `MaxPreferredAge` | `int?` | se ambos presentes, `Min <= Max` (validado); mesmo limite de sanidade |
| `MaxDistanceKm` | `int?` | distância máxima; se presente, 1–500 (limite de sanidade) |
| `AvailableWeekdays` | `List<DayOfWeek>` | reaproveita o enum nativo do .NET, não inventa um novo |
| `PreferredTimesOfDay` | `List<TimeOfDay>` | enum local (`Manha`, `Tarde`, `Noite`) |

**Armazenamento dos campos de lista (achado do Advisor):** EF Core 10 + Npgsql mapeiam `List<TEnum>` como *primitive collection* (`integer[]` nativo por padrão). Para não acoplar o dado gravado à ordem numérica do enum (frágil a reordenação, e ilegível em `psql`), cada propriedade de lista usa `.ElementType().HasConversion<string>()` — grava como `text[]` (nomes do enum, ex. `{Futsal,Society}`), facilita reconciliação futura com a spec 0006 por nome. Todas as colunas de lista são `NOT NULL` com default `'{}'` — **vazio, nunca `null`**, significa "sem preferência"; um usuário sem nenhuma preferência salva ainda recebe `200` com arrays vazios em todos os campos (nunca `404`) — não há linha de `UserPreference` criada no registro (diferente de `UserProfile`); o `GET`/`PUT` fazem upsert (cria a linha na primeira escrita; leitura antes da primeira escrita devolve os defaults vazios sem precisar de linha no banco). Contrato JSON usa **strings** em todos os arrays de enum (não inteiros) — evita a ambiguidade de `DayOfWeek` (domingo = 0) e deixa o valor legível; `PUT` rejeita qualquer string fora do enum (`400`) e remove duplicatas silenciosamente antes de salvar.

PII: `BirthDate`, `Phone`, `AddressStreet/City/State/ZipCode` são dado pessoal (`SECURITY.md`) — nunca logados, nunca em endpoint público, anonimizáveis no futuro (campos já `nullable`). `UserPreference` não é PII sensível (preferências, não identificação).

## Integrações

Nenhuma integração externa nesta spec (sem Supabase Storage — placeholder de foto; sem Google Maps — endereço é texto livre, não geocodificado aqui).

## Decisões e premissas

- **Decisão:** `SportCategory`/`CompetitionLevel`/`TimeOfDay` usados em `UserPreference` são enums **locais ao módulo Users**, não uma tabela compartilhada. Motivo: a tabela real (`SportCategory`/`CompetitionLevel` como entidades do módulo Matches, "extensível") só nasce na spec 0006 (`.plans/p0-core-mvp-breakdown.md`, backlog); nenhum módulo pode referenciar a entidade de outro (ADR 0007); e esta spec não consome esses valores em filtro algum (isso é spec 0008). Reversível: quando 0006/0008 precisarem reconciliar, decidem a tradução (não é uma migration destrutiva aqui, só valores novos possíveis depois).
- **Decisão:** dias da semana usam `System.DayOfWeek` (nativo do .NET), não um enum novo — evita duplicar um conceito que a BCL já modela igual.
- **Decisão:** `FullName` não é editável nesta spec (a spec não o lista em "O que fazer" como campo a expandir) — fica como está desde a spec 0002.
- **Decisão:** sem rate limiting nos endpoints novos (ver "Não-objetivos"); registrar a ausência explicitamente na seção de rate limit do `API.md` (para não parecer uma lacuna esquecida).
- **Decisão (achado do Advisor — evita conflito com o ADR 0008):** a FK de `UserPreference` é declarada **dentro do módulo Users**, em `UserPreferenceConfiguration` (`UserPreference.Id → UserProfiles.Id`, `DeleteBehavior.Cascade`), **não** em `CrossModuleRelationships.cs`. O ADR 0008 e o comentário em `CrossModuleRelationships.cs` tratam `UserProfile → AspNetUsers` como a "única exceção justificada" de cascata cross-módulo; `UserPreference` depender de `UserProfile` (mesmo módulo) em vez de depender diretamente de `AspNetUsers` evita reabrir essa exceção, e a cascata efetiva continua idêntica pela cadeia `AspNetUsers → UserProfiles → UserPreferences`. `CrossModuleRelationships.cs`/ADR 0008 não mudam.
- **Premissa (confirmada pela própria spec):** upload de foto fica para o P1; `PhotoUrl` é só um campo nulo-por-padrão, somente leitura, sem endpoint de upload.
- **Premissa (resolvida pelo próprio exemplo da spec, R6):** nome de exibição = primeiro nome + inicial do último sobrenome + ".". Nome de uma palavra só: retorna como está.
- **Dúvida em aberto:** nenhuma bloqueante.

## Abordagem

1. Migration expandindo `UserProfile` (novos campos nuláveis, `HasMaxLength` por campo) + criando `UserPreference` (módulo Users, `Infrastructure/UserPreferenceConfiguration.cs`, FK para `UserProfiles.Id` dentro do próprio módulo — ver "Decisões e premissas").
2. `Application/`: casos de uso `GetUserProfileUseCase`/`UpdateUserProfileUseCase` e `GetUserPreferencesUseCase`/`UpdateUserPreferencesUseCase` (com upsert — ver contrato de dados), com validação de campo (CEP, telefone, data de nascimento, UF, faixa etária, distância, `Enum.IsDefined` + dedupe nas listas) retornando um outcome com lista de erros (mesmo padrão de `RegisterUserOutcome`/`ChangePasswordOutcome`). `DisplayNameFormatter` (função pura, testável isoladamente) implementa R6, exposto em `ProfileResponse.displayName`.
3. `Presentation/Controllers/MeController.cs` (módulo Users, `[Route("api/v1/me")]`, `[Authorize(Policy = Policies.EmailVerified)]`): `GET/PUT profile`, `GET/PUT preferences`. Lê o `userId` via `User.FindFirstValue(ClaimTypes.NameIdentifier)` (sem referenciar `ApplicationUser`).
4. **Wiring do host/módulo (achado do Advisor — sem isso o controller responde 404 ou não compila):**
   - `src/Modules/Users/Fecha11.Modules.Users.csproj`: adicionar `<FrameworkReference Include="Microsoft.AspNetCore.App" />` (`ControllerBase` não compila sem isso — o módulo hoje não tem nenhum controller).
   - `src/Api/Program.cs`: `AddControllers()` precisa de `.AddApplicationPart(typeof(UserProfile).Assembly)` (ou equivalente) para o assembly do módulo Users, do mesmo jeito que já existe para o Identity.
   - `UsersModuleExtensions.AddUsersModule()`: registrar os 4 novos casos de uso (`AddScoped`).
   - `web/next.config.ts`: adicionar rewrite para `/api/v1/me/:path*` (hoje só existe para `/api/v1/auth/:path*`) — sem isso o Next devolve `404` antes de chegar no back.
5. Front-end: reescrever `web/app/perfil/page.tsx` com duas seções (dados pessoais, preferências), consumindo `GET /api/v1/auth/me` (e-mail) + os 4 endpoints novos via `apiFetch`, mesmo padrão de estado/validação de `perfil/senha/page.tsx`. Manter o link "Trocar senha" e o botão "Sair" existentes. "Cancelar edição" restaura o último snapshot carregado em memória (sem novo `GET`).
6. Atualizar `.docs/API.md` (nova seção de endpoints, nota de rewrite, nota de ausência de rate limit) e `.docs/DATA.md` (schema real de `UserProfile`/`UserPreference`, hoje só lógico).

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Perfil (dados pessoais) — migration de expansão de `UserProfile`, wiring do host/módulo (csproj, `AddApplicationPart`, DI, rewrite), `GET/PUT /api/v1/me/profile`, validação (CEP/telefone/UF/data), `DisplayNameFormatter` (R6) | R1, R2, R3, R5, R6 | Integração (xUnit + Postgres real): ver/editar perfil, validação de campo inválido (CEP malformado, data futura, UF inválida), isolamento por usuário (token de A nunca lê/edita dado de B), `PhotoUrl` sempre `null` mesmo enviando um valor no `PUT`, PII (telefone/endereço/data enviados num `PUT`) nunca aparece no log capturado pelo teste. Unitário: `DisplayNameFormatter` (nome de 1/2/3+ palavras, espaços extras, inicial acentuada, nome vazio). | **concluída** — `src/Tests/Fecha11.Api.Tests/Users/ProfileTests.cs` (8 fatos/teorias, 13 casos) + `DisplayNameFormatterTests.cs` (9 casos). Suíte completa: `dotnet test Fecha11.slnx` → 101/101 (verificado 2x de forma independente da sessão principal; uma falha isolada de `EmailVerificationTests` nessa execução se mostrou flutuante — passou sozinha e na rodada seguinte da suíte completa, ruído conhecido de contenção da fila do Hangfire com o servidor de dev em execução, não uma regressão desta fatia). Implementação revisada arquivo a arquivo contra o plano antes dos testes (migration, `DisplayNameFormatter`, `GetUserProfileUseCase`, `UpdateUserProfileUseCase`, `MeController`, wiring do host/módulo) — sem desvio. |
| 2 | Preferências esportivas — `UserPreference` (migration + FK local ao módulo), `GET/PUT /api/v1/me/preferences` | R4, R5 | Integração: `GET` antes de qualquer `PUT` devolve arrays vazios (sem linha criada), editar e persistir, validação (faixa etária invertida, distância fora de 1–500, valor de enum inválido no JSON rejeitado com `400`, duplicata removida silenciosamente), isolamento por usuário (token de A nunca lê/edita preferência de B). | **concluída** — `src/Tests/Fecha11.Api.Tests/Users/PreferencesTests.cs` (7 fatos + 1 teoria com 17 casos = 24 testes), cobrindo R4 (`GET` sem linha prévia → `200` com defaults vazios e 0 linhas no banco; `PUT` válido persiste e `GET` reflete nomes de enum, não números; segundo `PUT` substitui o conjunto inteiro, inclusive limpando com vazio/nulo, upsert continua em 1 linha; duplicata removida silenciosamente preservando a primeira ocorrência; faixa etária invertida rejeitada) e R5 (isolamento entre dois usuários, 1 linha por usuário). Os 17 casos de validação incluem o contrato estrito de nome de enum: `"0"` (bateria com `DayOfWeek.Sunday` por valor numérico) e `"sunday"` (caixa errada) são corretamente rejeitados, provando que `UpdateUserPreferencesUseCase.ValidateAndParseEnumList<TEnum>` só aceita o nome exato do enum (comparação ordinal), nunca o número nem variação de caixa. Suíte completa: `dotnet test Fecha11.slnx` → 125/125 (101 da fatia 1 + 24 novos), verificado 2x de forma independente da sessão principal, sem falha flutuante nesta rodada. Implementação revisada arquivo a arquivo contra o plano antes dos testes (migration `AddUserPreferences`, enums locais, `UserPreference`, `UserPreferenceConfiguration` — FK para `UserProfiles.Id` dentro do módulo Users, não em `CrossModuleRelationships.cs`, primitive collection `text[]` via `.ElementType().HasConversion<string>()`, `GetUserPreferencesUseCase`, `UpdateUserPreferencesUseCase`, extensão de `MeController`) — sem desvio do plano. |
| 3 | Tela de Perfil (front) — seções de dados pessoais e preferências, estados vazio/carregando/erro/sucesso | R1, R2, R3, R4 | Vitest: formulário e validação client-side. Playwright E2E: login → abrir perfil → editar e salvar dado pessoal → recarregar e ver persistido → editar preferência → recarregar e ver persistida. | **concluída** — `web/app/perfil/page.tsx` reescrito com duas seções independentes ("Dados pessoais", "Preferências esportivas"), cada uma com seu próprio `GET` em paralelo no mount, formulário, estado de salvar/cancelar/sucesso/erro de validação/erro de rede; preserva `perfil-email`/`perfil-id`/`trocar-senha-link`/`logout-button` dos quais `e2e/password-recovery.spec.ts` já dependia. `web/tests/perfil.test.tsx` (13 testes, Vitest/RTL): mount dispara os dois `GET`, falha isolada de uma seção não trava a outra, `PUT` com corpo correto (vazio → `null`, UF maiúscula), sucesso, erro de validação mantém os valores digitados, erro de rede, cancelar sem novo `GET`, toggle de checkbox envia o array certo, PII nunca aparece em nenhum console. `web/e2e/profile-preferences.spec.ts` (3 testes, Playwright, fluxo real): editar dado pessoal → salvar → recarregar → persistido; marcar categoria/dia → salvar → recarregar → persistido; CEP inválido → erro → não persiste. Suítes verificadas 2x de forma independente da sessão principal: `npm run test` → 64/64; `npx playwright test e2e/profile-preferences.spec.ts` → 3/3 (uma primeira rodada teve 1 falha por link de confirmação de e-mail inválido/expirado no `beforeAll` — mesma classe de ruído de contenção de fila do Hangfire com o servidor de dev já documentada na fatia 1 do back-end; rodada seguinte, imediata, 3/3 limpo — não é regressão desta fatia). `npm run lint`/`npx tsc --noEmit` limpos. Implementação revisada arquivo a arquivo contra o plano antes dos testes — sem desvio. |

## Arquivos previstos

- `src/Modules/Users/Domain/UserProfile.cs` — expandir com os novos campos.
- `src/Modules/Users/Domain/UserPreference.cs` — novo.
- `src/Modules/Users/Domain/SportCategory.cs`, `CompetitionLevel.cs`, `TimeOfDay.cs` — novos enums locais.
- `src/Modules/Users/Infrastructure/UserProfileConfiguration.cs` — atualizar.
- `src/Modules/Users/Infrastructure/UserPreferenceConfiguration.cs` — novo.
- `src/Modules/Users/Application/GetUserProfileUseCase.cs`, `UpdateUserProfileUseCase.cs`, `GetUserPreferencesUseCase.cs`, `UpdateUserPreferencesUseCase.cs`, `DisplayNameFormatter.cs` — novos.
- `src/Modules/Users/Presentation/Controllers/MeController.cs` — novo.
- `src/Api/Infrastructure/Migrations/*` — nova migration (ou duas, uma por fatia).
- `src/Api/Program.cs` — `AddApplicationPart` do assembly do módulo Users.
- `src/Modules/Users/Fecha11.Modules.Users.csproj` — `FrameworkReference` para `Microsoft.AspNetCore.App`.
- `web/next.config.ts` — rewrite para `/api/v1/me/:path*`.
- `src/Tests/Fecha11.Api.Tests/Users/ProfileTests.cs`, `PreferencesTests.cs` — novos.
- `web/app/perfil/page.tsx` — reescrever.
- `web/tests/perfil.test.tsx` — novo (Vitest).
- `web/e2e/profile-preferences.spec.ts` — novo (Playwright).
- `.docs/API.md`, `.docs/DATA.md` — atualizar.

## Testes

- **Unitário:** `DisplayNameFormatter` (back); validação client-side dos formulários (front, Vitest).
- **Integração:** CRUD de perfil e preferências contra Postgres real; validação de campo inválido; isolamento entre usuários (R5); PII nunca aparece em log capturado (mesmo padrão de captura de log já usado em `ChangePasswordTests.cs`/`RegistrationTestSupport.cs`); mensagens de erro de validação não ecoam o valor submetido.
- **E2E:** jornada completa de edição de perfil + preferências (Playwright).
- **Manual:** checklist de `QA.md` (responsividade, tema claro/escuro, navegação por teclado) na tela de Perfil.
- **Concorrência:** não há trava otimista nesta spec — duas edições concorrentes do mesmo usuário (ex.: duas abas) resolvem por "a última gravação vence" (`PUT` sobrescreve o conjunto inteiro); aceitável porque é o próprio usuário editando os próprios dados, sem efeito colateral em outro usuário. Registrado aqui para não ser "redescoberto" como bug depois.

## Riscos e rollback

- **Risco:** vazamento futuro de campo sensível se um endpoint público (ex.: spec 0009, "Organizado por") reaproveitar o DTO interno de `UserProfile` sem revisão. Mitigação: DTOs de resposta desta spec (`ProfileResponse`) nunca são reaproveitados fora do `MeController`; nome de exibição (`DisplayNameFormatter`) é a única superfície pensada para exposição pública futura.
- **Risco:** reconciliação futura entre os enums locais de categoria/nível (esta spec) e a entidade real do módulo Matches (spec 0006) — não é destrutivo (0006 decide a tradução), mas é dívida registrada.
- **Como reverter:** `dotnet ef database update` para a migration anterior; reverter o commit da spec (nenhuma outra spec depende de `UserPreference` ainda).

## Critério de pronto

- [x] R1–R6 com teste automatizado passando.
- [x] Gates 1–6 de `QA.md` verdes (ou falha pré-existente registrada, fora do escopo). Evidência (sessão principal, de forma independente dos subagents Dev/Tester): gate 1 `npm run lint` (web) limpo; gate 2 `dotnet format Fecha11.slnx --verify-no-changes` só acusa `src/Api/Program.cs:169-173`, idêntico ao conteúdo pré-spec (fora de qualquer hunk desta spec — mesma dívida de baseline já registrada na spec 0004); gate 3 `npm run build` (web) limpo, 11 rotas geradas; gate 4 `dotnet build Fecha11.slnx` limpo, 0 avisos (removido `PackageReference Microsoft.Extensions.DependencyInjection.Abstractions` redundante de `Fecha11.Modules.Users.csproj` — o `FrameworkReference` para `Microsoft.AspNetCore.App ` já o supre, mesmo padrão do módulo Identity, eliminando o aviso `NU1510` introduzido pela fatia 1 desta spec); gate 5 `dotnet test Fecha11.slnx` → 125/125 (verificado de novo após a remoção do pacote); gate 6 `npm run test` (web) → 64/64. Gate 8 (Playwright, fora do CI de PR mas parte do plano de testes desta spec) → `npx playwright test e2e/profile-preferences.spec.ts` 3/3, com uma falha isolada numa rodada anterior por link de confirmação de e-mail inválido/expirado (mesma classe de ruído de contenção de fila do Hangfire já documentada na fatia 1 do back-end desta spec — não reproduziu na rodada seguinte).
- [x] Nenhum dado sensível logado (checklist de `SECURITY.md`/`OBSERVABILITY.md`) — coberto por teste automatizado nas três fatias (back: `Profile_pii_is_never_logged`; front: `perfil.test.tsx`, PII nunca aparece em nenhum console).
- [x] `.docs/API.md` e `.docs/DATA.md` atualizados.
- [x] Sem ADR novo: a decisão dos enums locais e a FK dentro do módulo Users (ambas revisadas pelo Advisor) não alteram estrutura de pastas, contrato entre módulos, nem o ADR 0008 existente — são implementação dentro do módulo Users.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Nenhuma pergunta bloqueante identificada. | — | Não | — |
