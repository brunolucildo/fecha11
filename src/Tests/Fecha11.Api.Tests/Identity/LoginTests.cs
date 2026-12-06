using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using System.Text.Json;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fatia 1 da spec 0003 (`.plans/0003-login-session-protected-routes-plan.md`):
/// <c>POST /api/v1/auth/login</c> e <c>GET /api/v1/auth/me</c> protegido por
/// JWT, contra Postgres real. Cobre R1, R2, R3, R7 e R8 da spec 0003.
/// </summary>
public sealed class LoginTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string MePath = "/api/v1/auth/me";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string LogoutPath = "/api/v1/auth/logout";
    private const string RefreshCookieName = "fecha11_refresh";
    private const string InvalidCredentialsType = "https://fecha11.app/errors/invalid-credentials";
    private const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";

    private const string WrongPassword = "Senha-Errada#2026-Z9";

    private static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Login Teste",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);
    }

    /// <summary>Registra e confirma o e-mail pelo mesmo fluxo de produção (job de envio → link → confirm-email).</summary>
    private static async Task<Guid> RegisterAndConfirmAsync(WebApplicationFactory<Program> factory, HttpClient client, string email)
    {
        var userId = await RegisterAsync(client, email);
        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));

        var response = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return userId;
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync(LoginPath, new { email, password });

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var raw = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(raw);
    }

    private static string? ExtractRefreshCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return null;
        }

        var cookie = cookies.FirstOrDefault(c => c.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));
        if (cookie is null)
        {
            return null;
        }

        var valueEnd = cookie.IndexOf(';');
        return cookie[(RefreshCookieName.Length + 1)..(valueEnd < 0 ? cookie.Length : valueEnd)];
    }

    /// <summary>
    /// Token de acesso assinado manualmente, com a chave informada. Usado para
    /// (a) forjar um token com outra chave (caso 9) e (b) montar um token
    /// válido para uma conta não verificada (caso 10) — o login dessa conta é
    /// bloqueado, então o token só pode existir assinando com a mesma chave do
    /// servidor de teste (<see cref="DefaultTestJwtSigningKey"/>).
    /// </summary>
    private static string SignAccessToken(Guid userId, string signingKey)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: JwtTokenGenerator.Issuer,
            audience: JwtTokenGenerator.Audience,
            claims: new[]
            {
                new Claim(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            },
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R1/R2: login válido (conta verificada) → 200 com accessToken,
    // expiração futura, user { id, email } e Set-Cookie httpOnly do refresh.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Login_with_verified_account_returns_200_with_access_token_user_and_refresh_cookie()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("login");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);

            var response = await LoginAsync(client, email, ValidPassword);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            var root = body!.RootElement;

            var accessToken = root.GetProperty("accessToken").GetString();
            Assert.False(string.IsNullOrWhiteSpace(accessToken));

            var expiresAt = root.GetProperty("accessTokenExpiresAt").GetDateTimeOffset();
            Assert.True(expiresAt > DateTimeOffset.UtcNow, "accessTokenExpiresAt deve estar no futuro.");

            var user = root.GetProperty("user");
            Assert.Equal(userId.ToString(), user.GetProperty("id").GetString(), ignoreCase: true);
            Assert.Equal(email, user.GetProperty("email").GetString(), ignoreCase: true);

            // Refresh token só no cookie, nunca no corpo.
            Assert.False(root.TryGetProperty("refreshToken", out _));

            var setCookie = response.Headers.GetValues("Set-Cookie").FirstOrDefault(c => c.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));
            Assert.NotNull(setCookie);
            Assert.Contains("httponly", setCookie!, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(ExtractRefreshCookie(response)));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — R3: senha errada → 401 Problem Details genérico.
    // Caso 3 — R3: e-mail inexistente → mesmo 401 (mesmos type/title/detail).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Wrong_password_and_unknown_email_return_the_same_generic_401_problem()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("wrongpwd");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);

            var wrongPassword = await LoginAsync(client, email, WrongPassword);
            var unknownEmail = await LoginAsync(client, UniqueEmail("ghost"), WrongPassword);

            Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);

            using var wrongDoc = await ReadProblemAsync(wrongPassword);
            using var unknownDoc = await ReadProblemAsync(unknownEmail);

            Assert.Equal(InvalidCredentialsType, wrongDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal("E-mail ou senha incorretos", wrongDoc.RootElement.GetProperty("title").GetString());

            // R3: nenhuma diferença observável entre "senha errada" e "conta inexistente".
            Assert.Equal(wrongDoc.RootElement.GetProperty("type").GetString(), unknownDoc.RootElement.GetProperty("type").GetString());
            Assert.Equal(wrongDoc.RootElement.GetProperty("title").GetString(), unknownDoc.RootElement.GetProperty("title").GetString());
            Assert.Equal(wrongDoc.RootElement.GetProperty("detail").GetString(), unknownDoc.RootElement.GetProperty("detail").GetString());
            Assert.Equal(wrongDoc.RootElement.GetProperty("status").GetInt32(), unknownDoc.RootElement.GetProperty("status").GetInt32());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — R2: senha certa, conta não verificada → 403 email-not-verified
    // (mesmo type já usado pelo gate de acesso da spec 0002).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Correct_password_on_unverified_account_returns_403_email_not_verified()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("unverified");

        try
        {
            await RegisterAsync(client, email);

            var response = await LoginAsync(client, email, ValidPassword);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using var doc = await ReadProblemAsync(response);
            Assert.Equal(EmailNotVerifiedType, doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("E-mail não verificado", doc.RootElement.GetProperty("title").GetString());
            Assert.False(response.Headers.Contains("Set-Cookie"), "Login recusado não pode emitir refresh token.");
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — R3: 5 senhas erradas seguidas (MaxFailedAccessAttempts = 5
    // do Identity) bloqueiam a conta; a 6ª, com a senha CORRETA, ainda devolve
    // o mesmo 401 genérico.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Five_wrong_attempts_lock_the_account_and_correct_password_then_gets_the_same_generic_401()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("lockout");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);

            for (var i = 0; i < 5; i++)
            {
                var attempt = await LoginAsync(client, email, WrongPassword);
                Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
            }

            var correctWhileLocked = await LoginAsync(client, email, ValidPassword);

            Assert.Equal(HttpStatusCode.Unauthorized, correctWhileLocked.StatusCode);
            using var doc = await ReadProblemAsync(correctWhileLocked);
            Assert.Equal(InvalidCredentialsType, doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("E-mail ou senha incorretos", doc.RootElement.GetProperty("title").GetString());
            Assert.False(correctWhileLocked.Headers.Contains("Set-Cookie"), "Conta bloqueada não pode emitir refresh token.");
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 6 — R8: nenhuma senha nem token em log. A captura precisa ter
    // registrado algo durante o login (prova que o capturador funcionou).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Successful_login_logs_nothing_containing_password_access_token_or_refresh_token()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("nolog");

        try
        {
            var userId = await RegisterAsync(client, email);
            await RunSendVerificationJobAsync(factory, userId);
            var (_, token) = ParseLink(GetLastLink(factory, email));
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(ConfirmPath, new { userId, token })).StatusCode);

            var entriesBefore = factory.Logs.Entries.Count;

            var response = await LoginAsync(client, email, ValidPassword);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            var accessToken = body!.RootElement.GetProperty("accessToken").GetString()!;
            var refreshToken = ExtractRefreshCookie(response)!;

            var entries = factory.Logs.Entries;
            Assert.True(entries.Count > entriesBefore, "A captura de log deve ter registrado algo durante o login.");

            Assert.DoesNotContain(entries, e => e.Contains(ValidPassword, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(accessToken, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(refreshToken, StringComparison.Ordinal));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7 — R7: GET /me sem token → 401 Problem Details + WWW-Authenticate.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Me_without_token_returns_401_problem_details_with_www_authenticate()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        var response = await client.GetAsync(MePath);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.WwwAuthenticate.Any(), "WWW-Authenticate deve estar presente.");
        using var doc = await ReadProblemAsync(response);
        Assert.Equal("https://fecha11.app/errors/unauthenticated", doc.RootElement.GetProperty("type").GetString());
    }

    // ---------------------------------------------------------------------
    // Caso 8 — R7: GET /me com access token de login válido → 200 { id, email }.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Me_with_valid_login_token_returns_200_with_the_logged_user()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("me");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);

            var login = await LoginAsync(client, email, ValidPassword);
            using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
            var accessToken = loginBody!.RootElement.GetProperty("accessToken").GetString()!;

            using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.Equal(userId.ToString(), body!.RootElement.GetProperty("id").GetString(), ignoreCase: true);
            Assert.Equal(email, body.RootElement.GetProperty("email").GetString(), ignoreCase: true);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 9 — R7: token assinado com outra chave → mesmo 401 do caso 7.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Me_with_token_signed_by_another_key_returns_401()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        var forged = SignAccessToken(
            Guid.NewGuid(),
            "chave-de-outro-emissor-que-nao-e-a-do-servidor-de-teste-32-bytes");

        using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", forged);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.WwwAuthenticate.Any(), "WWW-Authenticate deve estar presente.");
        using var doc = await ReadProblemAsync(response);
        Assert.Equal("https://fecha11.app/errors/unauthenticated", doc.RootElement.GetProperty("type").GetString());
    }

    // ---------------------------------------------------------------------
    // Caso 10 — R7 (defesa em profundidade): token válido de uma conta NÃO
    // verificada → 403 email-not-verified pela policy EmailVerified. O login
    // dessa conta é recusado (caso 4), então o token é assinado diretamente
    // com a chave de teste do servidor (mesma que o host usa).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Me_with_valid_token_for_unverified_account_returns_403_email_not_verified()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("unverifiedme");

        try
        {
            var userId = await RegisterAsync(client, email);
            var token = SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            using var doc = await ReadProblemAsync(response);
            Assert.Equal(EmailNotVerifiedType, doc.RootElement.GetProperty("type").GetString());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 11 — rate limit no login (AuthEndpoints, herdado pela classe do
    // AuthController): com limite 5/min por IP, a 6ª tentativa de login recebe
    // 429 (não 401). Usa e-mails inexistentes: não há lockout em jogo, só o
    // limiter.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Sixth_login_attempt_within_a_minute_is_rate_limited_with_429_not_401()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null, authEndpointsPermitLimit: 5);
        using var client = factory.CreateClient();

        for (var i = 1; i <= 5; i++)
        {
            var attempt = await LoginAsync(client, UniqueEmail("loginrl"), WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }

        var sixth = await LoginAsync(client, UniqueEmail("loginrl"), WrongPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        using var doc = await ReadProblemAsync(sixth);
        Assert.NotEqual(InvalidCredentialsType, doc.RootElement.GetProperty("type").GetString());
    }

    // ---------------------------------------------------------------------
    // Caso 12 — R8: nenhuma senha nem token em log também nos caminhos de
    // falha e de sessão: senha errada no login, refresh bem-sucedido (o novo
    // refresh token não pode aparecer em log) e logout (o token apresentado
    // não pode aparecer em log). Cada passo precisa ter gerado log, para
    // provar que a captura funcionou.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Failed_login_refresh_and_logout_log_nothing_containing_password_or_tokens()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var email = UniqueEmail("nologpaths");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);

            // (1) Login com senha errada.
            var beforeWrong = factory.Logs.Entries.Count;
            var wrong = await LoginAsync(client, email, WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.True(factory.Logs.Entries.Count > beforeWrong, "A captura deve ter registrado algo na falha de login.");

            // (2) Login válido, para obter access token e refresh token.
            var login = await LoginAsync(client, email, ValidPassword);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
            var accessToken = loginBody!.RootElement.GetProperty("accessToken").GetString()!;
            var loginRefresh = ExtractRefreshCookie(login)!;

            // (3) Refresh bem-sucedido: o refresh token NOVO não pode aparecer em log.
            var beforeRefresh = factory.Logs.Entries.Count;
            using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, RefreshPath);
            refreshRequest.Headers.Add("Cookie", $"{RefreshCookieName}={loginRefresh}");
            var refresh = await client.SendAsync(refreshRequest);
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            var rotatedRefresh = ExtractRefreshCookie(refresh)!;
            Assert.False(string.IsNullOrEmpty(rotatedRefresh));
            Assert.True(factory.Logs.Entries.Count > beforeRefresh, "A captura deve ter registrado algo no refresh.");

            // (4) Logout com o refresh token rotacionado: o token apresentado não pode aparecer em log.
            var beforeLogout = factory.Logs.Entries.Count;
            using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, LogoutPath);
            logoutRequest.Headers.Add("Cookie", $"{RefreshCookieName}={rotatedRefresh}");
            var logout = await client.SendAsync(logoutRequest);
            Assert.Equal(HttpStatusCode.OK, logout.StatusCode);
            Assert.True(factory.Logs.Entries.Count > beforeLogout, "A captura deve ter registrado algo no logout.");

            var entries = factory.Logs.Entries;
            Assert.DoesNotContain(entries, e => e.Contains(WrongPassword, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(ValidPassword, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(accessToken, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(loginRefresh, StringComparison.Ordinal));
            Assert.DoesNotContain(entries, e => e.Contains(rotatedRefresh, StringComparison.Ordinal));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }
}
