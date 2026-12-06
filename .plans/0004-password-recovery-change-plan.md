# Plano — Password recovery & change

- **Status:** concluído
- **Revisado por:** Advisor (Opus), 2026-12-06, 2 passadas:
  - **1ª passada:** encontrou 1 bloqueante de design (B1: revogação em massa podia correr em paralelo com uma rotação em andamento e deixar um token filho vivo por até 30 dias) e 1 decisão de produto (B2: o que fazer com conta existente mas não verificada em `forgot-password` — **decisão do Bruno: uma redefinição bem-sucedida também confirma o e-mail**, já que receber e usar o link prova posse do e-mail tanto quanto o link de verificação), além dos itens importantes I1–I7 e menores M6/M7/M8/M10/M11.
  - **2ª passada (confirmação):** achou que a correção de B1 ainda tinha uma lacuna (o passo 1 do `RefreshTokenRevoker` filtrava por `RevokedAt == null`, deixando escapar uma família no meio da rotação) e que o texto sobre o cache de graça (achado I1) estava incorreto (a entrada do token antigo não era invalidada). Ambos corrigidos nesta versão (ver "Troca autenticada" nas Decisões); a seção "Riscos e rollback" também foi corrigida para não contradizer mais as decisões de I1/I2.
  - **3ª passada (confirmação final, sobre a correção da 2ª):** confirmou que o passo 1 (`ExpiresAt > now`, sem filtrar `RevokedAt`) fecha a lacuna (o filho herda o `ExpiresAt` da linha antiga, então a família nunca desaparece da lista durante a janela de rotação) e que invalidar todas as linhas não expiradas fecha a lacuna do cache de graça (o `Store` do token antigo roda antes do `using` do lock ser liberado, então a entrada já existe quando o revoker chega). **Veredito: pronto para implementar.** Apontou 2 notas menores para a implementação (não bloqueantes, ver "Decisões", "Troca autenticada"): (a) não há transação entre `ChangePasswordAsync`/`ResetPasswordAsync` e a chamada ao `RefreshTokenRevoker` — se o revoker falhar depois da senha já ter trocado, as sessões antigas sobrevivem; (b) a leitura das linhas dentro do lock (passo 2) precisa vir fresca do banco, não de uma entidade já rastreada pelo mesmo `DbContext` de uma leitura anterior no mesmo request.
  - Todos os achados das três passadas estão incorporados nesta versão.
- **Slug:** password-recovery-change
- **Spec:** `.specs/0004-password-recovery-change.md`
- **Data:** 2026-12-06

## Contexto

Specs 0002 (cadastro/verificação de e-mail) e 0003 (login/sessão JWT + refresh rotativo) já estão implementadas e mescladas (`main`). Esta spec cobre as duas funcionalidades de senha que faltam: recuperação (usuário esqueceu a senha, não está logado) e troca autenticada (usuário logado quer trocar por segurança). As duas compartilham a mesma superfície de risco (trocar a credencial de acesso) e o mesmo efeito colateral (invalidar refresh tokens antigos).

Infraestrutura já pronta para reaproveitar sem alteração:
- **E-mail transacional:** Hangfire + Resend/fake em dev (`IVerificationEmailSender`/`SendVerificationEmailJob`, spec 0002) — o padrão desta spec é o mesmo, com classes próprias (ver "Decisões").
- **Refresh token/rotação:** `RefreshToken` (entidade, módulo Identity), `RefreshTokenHasher`, `RefreshTokenRotationCache` (spec 0003, ADR 0009) — esta spec só adiciona uma forma nova de revogar (em massa, por usuário), não mexe na rotação em si.
- **Identity:** `UserManager<ApplicationUser>` já expõe `GeneratePasswordResetTokenAsync`/`ResetPasswordAsync`/`ChangePasswordAsync` nativos — não precisa de token próprio como o de confirmação de e-mail (`EmailConfirmationTokenProvider`), só configurar o `TokenLifespan` do provider "Default" (ver "Decisões").
- **Rate limit/Problem Details/ErrorDescriberPtBr:** reaproveitados sem alteração estrutural.

**Sem migration nesta spec:** nenhuma entidade nova, nenhum campo novo — só uso dos mecanismos já existentes do Identity e do `RefreshToken`.

## Objetivo

Usuário que esqueceu a senha consegue redefini-la via link de e-mail de uso único; usuário logado consegue trocar a própria senha informando a atual. Nos dois casos, sessões antigas (refresh tokens) são invalidadas — no caminho de redefinição, todas; no de troca autenticada, todas exceto a sessão que fez a troca.

## Não-objetivos

Cadastro/login/sessão (0002/0003, pré-requisitos, não alterados aqui). Autenticação de dois fatores (fora do MVP). Tela de perfil completa (spec 0005) — a troca de senha ganha uma página própria (`/perfil/senha`), não espera a spec de perfil.

## Usuários e permissões

Mesma regra das specs 0002/0003: qualquer usuário com e-mail verificado. `forgot-password`/`reset-password` são anônimos por natureza (quem esqueceu a senha não está logado); `change-password` exige sessão válida (`[Authorize(Policy = Policies.EmailVerified)]`, mesma policy de `/me`).

## Fluxos e estados

Ver spec, seção 5. Caminho feliz (recuperação): pede redefinição → recebe e-mail → clica no link → define nova senha → sessões antigas invalidadas → loga com a nova senha. Caminho feliz (troca autenticada): logado informa senha atual + nova → senha trocada → outras sessões invalidadas, a atual continua. Erros: link expirado/já usado, senha atual errada, nova senha fraca — mensagens específicas (nunca revela se um e-mail existe, R2).

## Requisitos

| ID | Requisito | Prioridade | Critério de aceite |
|---|---|---|---|
| R1–R7 | Ver `.specs/0004-password-recovery-change.md`, seção 4 (não duplicado aqui) | Must | Ver spec |

## Contratos de dados

Nenhuma entidade nova. Reaproveita:
- `ApplicationUser` (Identity nativo: `PasswordHash`, `SecurityStamp`, `AccessFailedCount`/`LockoutEnd` já existentes).
- `RefreshToken` (spec 0003) — ganha uma nova forma de revogação em massa (por `UserId`, com ou sem exceção de família), além da já existente por `Id`/`FamilyId`.

**PII/segredos:** nunca logar a senha (atual ou nova) nem o token de redefinição em texto puro (mesma regra de R8 da spec 0003, estendida aqui). O link de redefinição (com o token) nunca aparece em log.

## Contratos HTTP

Todos sob `/api/v1/auth/`, mesma `AuthController`, Problem Details para erro, `[AllowAnonymous]` explícito em `forgot-password`/`reset-password` (os únicos públicos desta spec).

| Endpoint | Request | Sucesso | Erros |
|---|---|---|---|
| `POST /api/v1/auth/forgot-password` | `{ email }` | `202 Accepted` (sempre, independente de o e-mail existir — R2) | — |
| `POST /api/v1/auth/reset-password` | `{ userId, token, newPassword, newPasswordConfirmation }` | `200 OK` (sem corpo) | `400` Problem Details `invalid-or-expired-reset-link` (token inválido/expirado/já usado, ou `userId` que não corresponde a ninguém); `400` `ValidationProblemDetails` (nova senha não atende à política, ou confirmação não bate — mesma checagem manual de `RegisterRequest`) |
| `POST /api/v1/auth/change-password` | `{ currentPassword, newPassword, newPasswordConfirmation }` (autenticado, `Authorization: Bearer`) | `200 OK` (sem corpo) | `400` Problem Details `incorrect-current-password`; `400` `ValidationProblemDetails` (nova senha não atende à política, ou confirmação não bate); `401` se não autenticado (`[Authorize]` padrão) |

**Nota de forma dos DTOs (achado M6 do Advisor, mesma convenção de `AuthController` já em produção):** `ForgotPasswordRequest(string? Email)` **sem** `[EmailAddress]` (mesmo motivo de `LoginRequest`: validação de formato de e-mail não é o gate certo para um campo que também serve para checar existência sem vazar informação) — a normalização/validação de formato acontece dentro do caso de uso, não via `DataAnnotations`. `ResetPasswordRequest.UserId` é `string?`, não `Guid` (mesma convenção de `ConfirmEmailRequest.UserId`) — o parse para `Guid` acontece no caso de uso, e um `userId` malformado cai no mesmo branch de "não corresponde a ninguém" (`invalid-or-expired-reset-link`), sem expor a diferença.

**Rate limit:** os 3 endpoints ficam na policy de classe já aplicada (`RateLimiterPolicyNames.AuthEndpoints`, sem override) — nenhum deles é `[EnableRateLimiting(SessionMaintenance)]` como `me`/`refresh`/`logout`, porque todos envolvem verificar ou trocar uma credencial (mesma categoria de risco de força bruta de `login`/`register`), não manutenção de sessão.

## Integrações

Nenhuma integração externa nova. Reaproveita Hangfire/Resend (spec 0002, infraestrutura idêntica, classes próprias — ver "Decisões").

## Decisões e premissas

### E-mail de redefinição: classes próprias, por simetria com a spec 0002

- **Decisão:** em vez de generalizar `IVerificationEmailSender` para qualquer tipo de e-mail transacional (abstração especulativa, `.docs/DEVELOPMENT.md`), criar o mesmo trio já estabelecido, com nomes próprios: `IPasswordResetEmailSender`, `ResendPasswordResetEmailSender` (produção/fora de Development), `FakePasswordResetEmailSender` (só Development, backing store em memória do último link por e-mail, exposto via `GET /api/v1/dev/last-password-reset-email?to=`, mapeado só em Development — mesmo padrão exato de `GET /api/v1/dev/last-email`). `SendPasswordResetEmailJob` (Hangfire, `[AutomaticRetry(Attempts = 3)]`) mirror de `SendVerificationEmailJob`: recebe só `userId`, gera o token **dentro da execução** (nunca no enfileiramento — mesmo motivo de segurança já documentado em `SendVerificationEmailJob`), monta o link `{FRONTEND_URL}/redefinir-senha?userId=...&token=...` (token reembrulhado em Base64Url, mesma técnica).
- **Decisão (token de redefinição, resolve a premissa não bloqueante da spec):** `services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(1))` em `IdentityModuleExtensions` — configura o provider **"Default"** do Identity (usado por `GeneratePasswordResetTokenAsync`/`ResetPasswordAsync` sem nome explícito), que hoje não é usado por mais nada no projeto (o comentário em `EmailConfirmationTokenProvider.cs`, escrito na spec 0002, já previa isso: "um provider nomeado separado para a confirmação de e-mail evita misturar os dois fluxos" — ou seja, o "Default" ficou livre de propósito para a recuperação de senha usar com seu próprio `TokenLifespan` de 1h, mais curto que as 24h da confirmação de e-mail, sem precisar de uma classe de provider nomeada própria). Não é uma dependência nova nem padrão novo — só configuração do que o Identity já expõe.
- **Decisão:** `RequestPasswordResetUseCase` chama `UserManager.UpdateSecurityStampAsync(user)` antes de enfileirar o job, exatamente como `ResendVerificationUseCase` já faz — invalida qualquer link de redefinição anterior ainda não usado (R4: só o mais recente é válido). Não afeta sessões ativas: `SecurityStamp` não participa da validação de `RefreshToken` nem do JWT (ambos independentes dele, ADR 0009) — só do token de redefinição/confirmação de e-mail do próprio Identity.
- **Decisão (throttle por e-mail, por simetria com `ResendVerificationThrottle`):** `ForgotPasswordThrottle` — mesma forma (janela de 60s por e-mail normalizado, `ConcurrentDictionary`, sem dependência nova), classe própria em vez de generalizar a existente (mesmo raciocínio de "sem abstração especulativa"; a existente já é pequena e específica do nome do fluxo que atende).
- **Decisão (R2 — corrigida após o Advisor, achado I2):** a spec pede explicitamente "garantir que o tempo de resposta não vaze... delay equivalente se necessário" — a versão anterior deste plano (conteúdo idêntico, sem delay) era um desvio não registrado dessa frase, já que o caminho "e-mail existe" faz uma escrita (`UpdateSecurityStampAsync`) e um `Enqueue` do Hangfire a mais que o caminho "e-mail não existe", uma diferença mensurável por amostragem. Corrigido: `RequestPasswordResetUseCase.ExecuteAsync` mede o tempo decorrido (`Stopwatch`) desde a entrada e, antes de retornar — em **qualquer** branch, inclusive o do throttle — completa até um piso fixo de 200ms (`await Task.Delay(remaining)` se `elapsed < 200ms`). Não precisa ser exato (a spec diz "delay equivalente", não "idêntico ao bit"): 200ms é uma folga generosa sobre o custo real (poucos ms localmente), sem atrapalhar a UX de quem está usando a conta de verdade.
- **Decisão (B2, confirmada pelo Bruno):** se o usuário existir, não importa o estado de `EmailConfirmed`, o fluxo de `forgot-password`/`reset-password` segue normalmente — o e-mail de redefinição é enviado igual. Ao final de um `reset-password` bem-sucedido, `ResetPasswordUseCase` também confirma o e-mail (`user.EmailConfirmed = true` + `UpdateAsync`, idempotente se já estava confirmado) e limpa o lockout (`SetLockoutEndDateAsync(user, null)` + `ResetAccessFailedCountAsync`, achado I6) — receber e usar o link de redefinição é prova de posse do e-mail equivalente à do link de verificação, e o usuário precisa conseguir logar imediatamente depois (métrica de sucesso da spec). Sem essa decisão, o `UpdateSecurityStampAsync` do `RequestPasswordResetUseCase` invalidaria o link de verificação pendente (os dois tokens do Identity embutem o mesmo `SecurityStamp`, mesmo usando providers com nomes diferentes — achado do Advisor, o comentário original de `EmailConfirmationTokenProvider.cs` estava errado nesse ponto) e o usuário ficaria com `403 email-not-verified` no login sem nenhum link válido para resolver sozinho.

### Redefinição (reset-password): revoga tudo

- **Decisão:** `ResetPasswordUseCase` decodifica o token (Base64Url → Base64, mesma técnica de `ConfirmEmailUseCase`), chama `UserManager.ResetPasswordAsync(user, decodedToken, newPassword)`. Erro com `Code == "InvalidToken"` → `InvalidOrExpired` (nunca diferencia "token errado" de "token expirado" — o `DataProtectorTokenProvider` também não diferencia, mesmo padrão de `ConfirmEmailUseCase`). Qualquer outro erro (política de senha, ou qualquer erro do Identity fora desses dois mapeados explicitamente) → `PasswordPolicyFailed` com a lista de `IdentityError` (mapeados em `ValidationProblem` pelo controller, mesmo padrão genérico já usado por `RegisterUserUseCase`/`AuthController.Register` — achado M7 do Advisor: não vale a pena filtrar código a código, o pior caso é uma mensagem de erro do Identity em inglês para um erro que não deveria acontecer no caminho normal, ex. `ConcurrencyFailure`).
- **Decisão (token inválido, senha fraca não consome o link):** se `ResetPasswordAsync` falhar por política de senha, o token **não foi consumido** (o `DataProtectorTokenProvider` só invalida por uso quando o `ResetPasswordAsync` tem sucesso — a troca de senha em si que atualiza o `SecurityStamp`). O mesmo link continua válido para uma tentativa seguinte com uma senha que atenda à política — coberto por teste (M8 do Advisor).
- **Decisão (B2, ver acima):** sucesso também confirma o e-mail (`EmailConfirmed = true`) e limpa o lockout.
- **Decisão (R7, caminho de redefinição):** sucesso revoga **todos** os refresh tokens ativos do usuário (todas as famílias — o usuário não estava logado em lugar nenhum "conhecido" para preservar). Implementado pelo helper `RefreshTokenRevoker` (ver "Troca autenticada" abaixo — o mesmo helper serve aos dois casos de uso, com ou sem família de exceção).
- **Decisão:** sem auto-login após redefinir — a spec não exige (critério de aceite só fala em "consegue definir uma nova senha pelo link"); a tela mostra sucesso com link para `/login`. Mais simples, e evita decidir "qual dispositivo recebe o cookie" quando o usuário pode estar completando o fluxo num dispositivo diferente de onde vai logar depois.
- **Decisão (R4, achado I5 do Advisor):** a tela `/redefinir-senha`, no estado de erro "link inválido ou expirado", mostra um link para `/esqueci-minha-senha` (mesmo padrão de `/confirmar-email`, que já oferece `/verifique-seu-email` no erro) — o critério de aceite do R4 explicitamente pede essa opção, que a versão anterior deste plano não citava.

### Troca autenticada (change-password): revoga tudo, exceto a sessão atual

- **Decisão:** `ChangePasswordUseCase` resolve o usuário via `UserManager.GetUserAsync(ClaimsPrincipal)` (mesmo padrão de `GetCurrentUserUseCase`). Antes de tentar a troca, checa `IsLockedOutAsync` (mesma sequência do `LoginUseCase`) — se bloqueado, `IncorrectCurrentPassword` genérico sem chamar `ChangePasswordAsync`. Senão, chama `UserManager.ChangePasswordAsync(user, currentPassword, newPassword)`. Erro com `Code == "PasswordMismatch"` → `AccessFailedAsync(user)` (achado I3 do Advisor: sem isso, alguém com um access token roubado — válido por até 15 min — podia tentar adivinhar a senha atual sem nenhum lockout, só o rate limit por IP, contornável trocando de IP) → `IncorrectCurrentPassword`. Sucesso → `ResetAccessFailedCountAsync`. Qualquer outro erro (política de senha) → `PasswordPolicyFailed`, mesmo tratamento genérico de `ResetPasswordUseCase`.
- **Decisão (R7, caminho de troca autenticada — "a sessão atual continua funcionando"):** o controller lê o cookie `fecha11_refresh` da requisição (mesma leitura que `refresh`/`logout` já fazem) e passa o valor em texto puro para o caso de uso. Resolução da família atual (achado I4 do Advisor, duas correções sobre a versão anterior):
  1. a linha encontrada pelo hash do cookie precisa pertencer ao **mesmo usuário autenticado** (`UserId == user.Id`) — um cookie de outra conta, ou forjado, é ignorado (não preserva nenhuma família).
  2. a busca pelo hash **não exige `RevokedAt == null`** — só `UserId` e `ExpiresAt` (absoluto) ainda não vencido. Isso evita um falso negativo real: se outra aba rotacionou o cookie um instante antes da troca de senha, o valor que chegou nesta requisição já está revogado no banco (substituído por um filho), mas a **família** continua sendo a sessão atual do usuário — descartar essa família só porque aquela linha específica já foi substituída deslogaria o próprio usuário sem necessidade.
  - **Caso de borda aceito, documentado:** se o cookie estiver ausente, ou não corresponder a nenhuma linha do próprio usuário dentro da validade, a troca ainda funciona, mas **todas** as famílias são revogadas, inclusive a "atual" — o usuário precisaria logar de novo nesse caso raro (não é o caminho real do front, que sempre manda o cookie em `/perfil/senha`). Fail-closed, mais seguro que o contrário.
- **Decisão (helper compartilhado, corrigido após o achado B1 do Advisor, e corrigido de novo após uma segunda passada do Advisor ter achado um resto do mesmo problema):** `RefreshTokenRevoker` (novo, `Infrastructure`, `Scoped`, depende de `DbContext` **e** `RefreshTokenRotationCache`) — `Task RevokeAllForUserAsync(Guid userId, Guid? exceptFamilyId, CancellationToken)`:
  1. Lista as `FamilyId` distintas do usuário com **pelo menos uma linha não expirada** (`ExpiresAt > now`, **sem** filtrar por `RevokedAt`), excluindo `exceptFamilyId` quando informado — leitura simples, fora de qualquer lock (só para saber quais famílias existem). **Importante (correção da 2ª passada do Advisor):** filtrar aqui por `RevokedAt == null` deixaria escapar uma família cujo único token ativo foi revogado pela `ExecuteUpdateAsync` da rotação um instante antes desta leitura, mas cujo filho ainda não foi inserido (`RefreshSessionUseCase` faz as duas operações em momentos diferentes, ainda dentro do lock da família) — nesse instante a família não tem nenhuma linha com `RevokedAt == null`, sumiria da lista, e o filho nasceria livre logo depois. Filtrar só por `ExpiresAt > now` garante que a família apareça na lista mesmo nesse meio-tempo (o token antigo, revogado ou não, ainda não expirou).
  2. Para **cada** família (uma de cada vez, nunca dois locks ao mesmo tempo — sem risco de deadlock): adquire o mesmo lock por família que `RefreshSessionUseCase` já usa (`RefreshTokenRotationCache.AcquireRotationLockAsync(familyId.ToString())`); **dentro do lock**, lê **todas** as linhas não expiradas da família (ativas ou já revogadas, não só as ativas — correção do achado "Importante 1" da 2ª passada do Advisor, ver abaixo), marca `RevokedAt = now` nas que ainda estiverem ativas (entidades rastreadas + `SaveChangesAsync`, não `ExecuteUpdateAsync` — como já estamos de posse exclusiva do lock da família, não precisa da atualização condicional atômica que a rotação concorrente exige) e, para **cada uma** dessas linhas (ativas e já revogadas), chama `rotationCache.Invalidate(row.TokenHash)`.
  - **Por que isso corrige o B1 do Advisor:** o lock por família serializa a revogação em massa contra qualquer rotação em andamento para a mesma família: ou a rotação termina (filho incluído) antes da revogação em massa conseguir o lock, ou a revogação em massa termina primeiro e a rotação, ao tentar o lock depois, encontra a linha antiga já revogada e falha normalmente (como qualquer reuso) — o filho nunca nasce livre, porque o passo 1 (corrigido acima) garante que a família nunca desaparece da lista durante essa janela.
  - **Por que invalidar o hash da linha já revogada também (não só das ativas):** o cache de graça de 30s (`RefreshTokenRotationCache`) é indexado pelo hash do token **antigo** de uma rotação, que **já está revogado** no banco no momento em que o cliente ainda pode reapresentá-lo dentro da janela de graça. Se o passo 2 só invalidasse o hash das linhas ainda ativas (o filho), a entrada do token antigo no cache continuaria viva por até 30s a mais — sem efeito prático grave (reapresentar o token antigo dentro da janela de graça só devolve o mesmo JWT já emitido e o filho, que agora foi revogado pelo passo 2, nada de sessão nova), mas inconsistente com a revogação que acabou de acontecer. Invalidar todas as linhas da família (ativas e revogadas) fecha essa lacuna sem custo adicional (já estão todas carregadas na mesma consulta).
  - **Risco residual aceito, de probabilidade muito baixa (achado da 2ª passada do Advisor):** um login concorrente que já validou a senha atual (mas ainda não terminou de inserir a nova família de refresh token) no exato instante em que um reset/troca de senha roda pode inserir essa família **depois** do passo 1 ter sido lido — ela sobrevive à revogação em massa. Janela de milissegundos (entre validar a senha e persistir a família), não os até 30 dias do B1 original; aceito sem mitigação adicional nesta spec.
  - **Nota de implementação (achado da 3ª passada do Advisor, não bloqueante):** não há transação entre `ChangePasswordAsync`/`ResetPasswordAsync` (que já persistiu a nova senha) e a chamada ao `RefreshTokenRevoker` — se o revoker lançar exceção depois da senha já ter trocado, as sessões antigas sobrevivem e a requisição retorna 500 ao usuário (que já tem a senha nova, mas pode não saber, já que recebeu erro). Aceito como risco: logar o erro (sem PII) e deixar subir como 500 genérico é preferível a mascarar a falha fingindo sucesso.
  - **Nota de implementação (achado da 3ª passada do Advisor, não bloqueante):** a releitura das linhas da família dentro do lock (passo 2) precisa vir fresca do banco — se o mesmo `DbContext` do request já estiver rastreando alguma dessas entidades de uma leitura anterior (ex.: o passo 1, se não usar projeção/`AsNoTracking`), o EF Core devolve a instância já rastreada (possivelmente desatualizada) em vez de reconsultar. O passo 1 deve projetar só os `FamilyId` (sem rastrear as entidades `RefreshToken`); o passo 2 é quem carrega as entidades completas, já dentro do lock.
- **Access token (JWT) continua válido até expirar naturalmente (até 15 min) mesmo depois da troca** — já é a mesma limitação aceita e documentada para o logout (R5 da spec 0003): o JWT não carrega `SecurityStamp`, é stateless por design. Nada muda aqui; só reafirma a limitação já conhecida (spec 0003, seção "Não-objetivos": "troca/recuperação de senha devem revogar todas as famílias de refresh token do usuário, já que o JWT não carrega SecurityStamp").

### Front-end

- **Decisão:** `forgot-password`/`reset-password` chamam o back **direto** via `getApiUrl()`/`NEXT_PUBLIC_API_URL` (igual a `register`/`confirm-email`/`resend-verification`), **não** pelo rewrite de sessão — não carregam nem dependem do cookie `fecha11_refresh`. `change-password` usa `apiFetch` (`lib/session.ts`, caminho relativo `/api/v1/auth/change-password`) — precisa do `Authorization: Bearer` (anexado automaticamente pelo helper) e é automaticamente coberto pelo rewrite existente (`/api/v1/auth/:path*` já casa com qualquer sub-rota, não só as 4 originais — ver `next.config.ts`), sem precisar editar o rewrite.
- **Decisão:** `/perfil/senha` já fica protegida pela regra existente de `proxy.ts` (`PROTECTED_ROUTE_PREFIXES = ["/perfil"]` com `matcher: ["/perfil", "/perfil/:path*"]`, spec 0003) — nenhuma alteração necessária em `proxy.ts`/`config.matcher`.
- **Decisão:** `reset-password`/`change-password` pedem confirmação da nova senha (`newPasswordConfirmation`), com a mesma checagem manual no controller já usada em `RegisterRequest` (antes de chamar o caso de uso) — consistência de UX com o cadastro.
- **Decisão (achado M10 do Advisor):** a tela `/redefinir-senha` lê `userId`/`token` da query string ao montar (`useSearchParams`), mas chama `router.replace("/redefinir-senha", { scroll: false })` logo em seguida, antes de qualquer interação do usuário — limpa a URL visível e o histórico do navegador para não deixar o token de uso único exposto em `document.referrer`/histórico depois que a página já capturou o valor em estado local.

## Abordagem

1. **Esqueci minha senha (R1, R2):** `IPasswordResetEmailSender`/`ResendPasswordResetEmailSender`/`FakePasswordResetEmailSender`/`SendPasswordResetEmailJob`, `ForgotPasswordThrottle`, `RequestPasswordResetUseCase`, `POST /forgot-password`, configuração do `TokenLifespan` do provider "Default" (1h), endpoint de dev `GET /api/v1/dev/last-password-reset-email`, tela `/esqueci-minha-senha`.
2. **Redefinir senha (R3, R4, R7 parcial):** `RefreshTokenRevoker`, `ResetPasswordUseCase`, `POST /reset-password`, tela `/redefinir-senha`.
3. **Trocar senha autenticada (R5, R6, R7 completo):** `ChangePasswordUseCase`, `POST /change-password`, tela `/perfil/senha` (+ link a partir de `/perfil`), E2E completo dos dois fluxos.

## Fatias de implementação

| # | Fatia | Requisitos | Testes | Status |
|---|---|---|---|---|
| 1 | Esqueci minha senha: infraestrutura de e-mail própria + throttle + endpoint + tela | R1, R2 | Integração (e-mail existente → 202 + link capturado pelo fake sender, token bem formado; e-mail inexistente → mesmo 202, nenhum link capturado; conta existente mas não verificada → mesmo 202, link enviado normalmente — B2; throttle de 60s por e-mail bloqueia reenvio imediato; tempo de resposta não cai abaixo do piso de 200ms em nenhum branch, inclusive o throttled — I2; nenhuma senha/token em log) | **concluída** — `PasswordResetRequestTests.cs` (8/8), suíte completa `Fecha11.Api.Tests` (60/60), `esqueci-minha-senha.test.tsx` (4/4), suíte completa Vitest (45/45). 1 ciclo de correção: Tester achou que uma exceção no branch "usuário existe" (`UpdateSecurityStampAsync`/`Enqueue`) podia vazar como 500 (quebra do R2, resposta deixaria de ser sempre 202) e que o `Task.Delay` do piso de 200ms usava o `CancellationToken` da requisição (abortável pelo cliente); Dev corrigiu com `try/catch` + log sem PII e `CancellationToken.None` no delay; suíte reconfirmada 60/60 e 45/45 depois da correção. |
| 2 | Redefinir senha: revogação em massa + endpoint + tela | R3, R4, R7 (caminho de redefinição) | Integração (token válido → 200, senha muda, login com a nova senha funciona, login com a antiga falha, refresh tokens anteriores do usuário todos revogados — inclusive de uma sessão ativa simulada; token já usado → 400 invalid-or-expired, idempotente na falha; token expirado — `TokenLifespan` encurtado só no teste via `PostConfigure` → 400; nova senha fraca → 400 ValidationProblemDetails, senha não muda e o token continua válido para nova tentativa — M8; sucesso confirma e-mail e limpa lockout — B2/I6). Front (Vitest): tela `/redefinir-senha` no estado de erro mostra o link para `/esqueci-minha-senha` (I5); query string é limpa via `router.replace` após ler `userId`/`token` (M10) | **concluída** — `PasswordResetTests.cs` (10/10, incluindo teste de corrida probabilístico sobre a revogação em massa e um mutante de sanidade que confirmou que desabilitar `rotationCache.Invalidate` quebra o teste — valida a correção do achado I1 do Advisor na prática), suíte completa `Fecha11.Api.Tests` (70/70), `redefinir-senha.test.tsx` (6/6), suíte completa Vitest (51/51). 0 ciclos de correção — nenhum bug de produção encontrado. |
| 3 | Trocar senha autenticada: endpoint + tela + E2E | R5, R6, R7 (caminho de troca) | Integração (senha atual certa + nova válida → 200, outras sessões revogadas, sessão atual continua funcionando — token de refresh da MESMA família ainda rotaciona; senha atual errada → 400, nada muda, incrementa `AccessFailedCount` — I3; senha atual errada repetidas vezes → lockout, `IncorrectCurrentPassword` mesmo com a senha certa até o lockout expirar — I3; nova senha fraca → 400, nada muda; sem autenticação → 401; cookie de refresh ausente na troca → revoga tudo, mesmo a "atual", conforme decisão documentada; cookie de outra conta/forjado → ignorado, revoga tudo — I4). E2E Playwright (`web/e2e/password-recovery.spec.ts`): caminho feliz de recuperação (pede redefinição → pega o link via `GET /api/v1/dev/last-password-reset-email` → define nova senha → loga com a nova senha) e caminho feliz de troca autenticada (loga → `/perfil/senha` → troca a senha → continua em `/perfil` → desloga e loga de novo só com a nova senha) | **concluída** — `ChangePasswordTests.cs` (9/9), suíte completa `Fecha11.Api.Tests` (79/79), `password-recovery.spec.ts` (2/2 novo), suíte E2E completa (10/10), suíte Vitest completa (51/51), lint/build do front limpos. 0 ciclos de correção — nenhum bug de produção encontrado nesta fatia. Gate `dotnet format --verify-no-changes` falha em `src/Api/Program.cs` linhas 166-170 (bloco `AddDataProtection`), mas é **pré-existente** (linhas fora de qualquer hunk desta spec, conteúdo idêntico ao de `main`, confirmado via `git show main:src/Api/Program.cs` e reproduzido isoladamente) — registrado como falha de baseline fora do escopo, não mascarado. |

## Arquivos previstos

- `src/Modules/Identity/Infrastructure/EmailSending/{IPasswordResetEmailSender,ResendPasswordResetEmailSender,FakePasswordResetEmailSender,SendPasswordResetEmailJob}.cs` (novos).
- `src/Modules/Identity/Infrastructure/ForgotPasswordThrottle.cs` (novo, mirror de `ResendVerificationThrottle`).
- `src/Modules/Identity/Infrastructure/RefreshTokenRevoker.cs` (novo).
- `src/Modules/Identity/Application/{RequestPasswordResetUseCase,ResetPasswordUseCase,ChangePasswordUseCase}.cs` (novos).
- `src/Modules/Identity/Presentation/Controllers/AuthController.cs` (estendido: 3 ações novas + DTOs).
- `src/Modules/Identity/Presentation/IdentityModuleExtensions.cs` (registra os novos serviços/casos de uso + `TokenLifespan` do provider "Default").
- `src/Modules/Identity/Infrastructure/RateLimiterPolicyNames.cs` (doc do `AuthEndpoints` atualizada: 7 endpoints, não mais 4).
- `src/Api/Program.cs` (registra `HttpClient` do `ResendPasswordResetEmailSender`/fake condicional — mesmo padrão do sender de verificação; endpoint de dev `last-password-reset-email`).
- `web/app/esqueci-minha-senha/page.tsx`, `web/app/redefinir-senha/page.tsx`, `web/app/perfil/senha/page.tsx` (novos).
- `web/app/perfil/page.tsx` (alterado: link para `/perfil/senha`).
- `web/e2e/password-recovery.spec.ts` (novo).
- Sem migration (sem entidade/campo novo).

## Testes

- **Integração:** banco real (Docker), via `VerificationTestFactory` já existente (genérica o bastante — `environment`/`resendApiKey`/`jwtSigningKey`/`authEndpointsPermitLimit` — não precisa de uma fábrica nova para esta spec).
- **E2E:** Playwright, os dois caminhos felizes (recuperação completa e troca autenticada), usando o endpoint de dev novo para capturar o link "enviado", mesmo padrão de `web/e2e/register.spec.ts`.
- **Manual:** checklist de `QA.md` nas 3 telas novas.

## Riscos e rollback

- **Risco (aceito, documentado):** access token (JWT) continua válido até expirar naturalmente (até 15 min) mesmo após troca/redefinição de senha — mesma limitação já aceita para logout (spec 0003, R5).
- **Risco (aceito, documentado, probabilidade muito baixa):** um login concorrente que validou a senha atual mas ainda não persistiu a nova família de refresh token no exato instante de um reset/troca de senha pode sobreviver à revogação em massa — janela de milissegundos, não os até 30 dias do B1 original (ver "Troca autenticada" nas Decisões). Sem mitigação adicional nesta spec.
- **Risco (aceito, documentado):** quem possui um access token roubado (válido por até 15 min) pode, ao errar repetidamente a senha atual em `change-password`, acionar o lockout do Identity e bloquear o login do dono da conta por alguns minutos (achado I3 — o lockout por `AccessFailedAsync` é necessário para impedir adivinhação de senha, mas essa é a troca aceita).
- **Como reverter:** reverter os commits desta spec (sem migration para reverter).

## Critério de pronto

- [x] Recuperação de senha funcionando de ponta a ponta (pedir → receber link → redefinir → logar com a nova senha), com banco real — `password-recovery.spec.ts` (Playwright).
- [x] Troca de senha autenticada funcionando de ponta a ponta (sessão atual sobrevive, outras são revogadas) — `password-recovery.spec.ts` (Playwright) + `ChangePasswordTests.cs` (integração).
- [x] E2E Playwright dos dois caminhos passando — 2/2 novos, 10/10 suíte completa.
- [x] Nenhuma senha (atual, nova) nem token de redefinição em log — coberto por teste nas 3 fatias.
- [x] Resposta de `forgot-password` idêntica para e-mail existente e inexistente (R2) — inclusive tempo de resposta (piso de 200ms).
- [x] Link de redefinição não pode ser reutilizado (R4) — `PasswordResetTests.cs`.
- [x] Documentação atualizada: `API.md` (3 endpoints novos + seção de rate limit), `SECURITY.md` (nova forma de revogação em massa, confirmação da regra de nunca logar senha/token aqui também).
- [x] `ADR 0009` atualizado (achado I7 do Advisor, não só `API.md`/`SECURITY.md`) com o design da revogação em massa com exceção de família e a reutilização do lock por família — item 8, adendo de 2026-12-06.

**Suíte final (reconfirmada de forma independente pela sessão principal, não só pelo relato do Tester):** back-end 79/79 (`Fecha11.Api.Tests`), front-end 51/51 (Vitest) + 10/10 (Playwright). `dotnet build`/`npm run lint`/`npm run build` limpos. Único gate não verde: `dotnet format --verify-no-changes` falha em `src/Api/Program.cs:166-170` — confirmado **pré-existente** (fora de qualquer hunk desta spec, idêntico a `main`), registrado como dívida de baseline fora do escopo desta spec.

## Perguntas abertas

| Pergunta | Impacto | Bloqueante? | Quem decide |
|---|---|---|---|
| Tempo de expiração do link de redefinição (premissa: 1h) | Baixo | Não, já assumida pela spec | Bruno, pode ajustar depois sem quebrar contrato |
