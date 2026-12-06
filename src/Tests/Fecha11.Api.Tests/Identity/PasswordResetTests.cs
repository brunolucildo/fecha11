using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Fecha11.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fabrica do teste de token expirado: ambiente Development, Hangfire sem
/// servidor de polling e <c>TokenLifespan</c> do provider "Default" do
/// Identity (usado por <c>GeneratePasswordResetTokenAsync</c>) encurtado
/// para 2 segundos — so neste host de teste. Producao continua com 1h
/// (<c>IdentityModuleExtensions</c>). Mesmo padrao de
/// <see cref="TokenProofFactory"/>, que encurta o provider de confirmacao.
/// </summary>
public sealed class ShortResetTokenFactory : WebApplicationFactory<Program>
{
    public static readonly TimeSpan TestTokenLifespan = TimeSpan.FromSeconds(2);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);

        builder.ConfigureTestServices(services =>
            services.Configure<DataProtectionTokenProviderOptions>(options =>
                options.TokenLifespan = TestTokenLifespan));
    }
}

/// <summary>
/// Testes da Fatia 2 da spec 0004 (`.plans/0004-password-recovery-change-plan.md`):
/// <c>POST /api/v1/auth/reset-password</c>, revogacao em massa de refresh
/// tokens (R7, caminho de redefinicao), token de uso unico, token expirado,
/// senha fraca sem consumir o link, <c>userId</c> malformado, confirmacao de
/// e-mail (B2), limpeza de lockout (I6) e ausencia de segredos em log (R8).
/// Contra Postgres real. Cobre R3, R4 e R7 (caminho de redefinicao).
/// </summary>
public sealed class PasswordResetTests
{
    private const string ForgotPath = "/api/v1/auth/forgot-password";
    private const string ResetPath = "/api/v1/auth/reset-password";
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string RefreshCookieName = "fecha11_refresh";
    private const string InvalidResetType = "https://fecha11.app/errors/invalid-or-expired-reset-link";
    private const string InvalidSessionType = "https://fecha11.app/errors/invalid-session";

    private const string NewPassword = "Nova-Senha#2027-B2";
    private const string WeakPassword = "fraca";

    private const int ConcurrentRounds = 5;

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Registra e confirma o e-mail pelo fluxo real (registro → job → link → confirm-email).</summary>
    private static async Task<Guid> RegisterAndConfirmAsync(WebApplicationFactory<Program> factory, HttpClient client, string email)
    {
        var userId = await RegisterAsync(client, email);
        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));

        var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        return userId;
    }

    /// <summary>Registra sem confirmar o e-mail.</summary>
    private static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Redefinicao Senha",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);
    }

    /// <summary>Pede a redefinicao (forgot-password), roda o job de envio e devolve o link capturado pelo fake sender.</summary>
    private static async Task<string> RequestResetLinkAsync(WebApplicationFactory<Program> factory, HttpClient client, Guid userId, string email)
    {
        var response = await client.PostAsJsonAsync(ForgotPath, new { email });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var job = ActivatorUtilities.CreateInstance<SendPasswordResetEmailJob>(scope.ServiceProvider);
            await job.ExecuteAsync(userId, CancellationToken.None);
        }

        var sender = factory.Services.GetRequiredService<FakePasswordResetEmailSender>();
        Assert.True(sender.TryGetLastLink(email, out var link), $"Nenhum link de redefinicao capturado para {email}.");
        return link;
    }

    private static async Task<HttpResponseMessage> ResetAsync(HttpClient client, string? userId, string? token, string newPassword) =>
        await client.PostAsJsonAsync(ResetPath, new
        {
            userId,
            token,
            newPassword,
            newPasswordConfirmation = newPassword,
        });

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync(LoginPath, new { email, password });

    /// <summary>Valor do cookie <c>fecha11_refresh</c> no <c>Set-Cookie</c> (null se ausente).</summary>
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

    /// <summary>Cliente sem cookie automatico: so o cookie que o teste envia chega ao servidor.</summary>
    private static HttpClient CreateClientWithManualCookies(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static async Task<string> LoginAndGetRefreshCookieAsync(HttpClient client, string email, string password)
    {
        var response = await LoginAsync(client, email, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = ExtractRefreshCookie(response);
        Assert.False(string.IsNullOrEmpty(cookie));
        return cookie!;
    }

    private static async Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshCookieValue)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RefreshPath);
        request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookieValue}");
        return await client.SendAsync(request);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task AssertInvalidResetLinkAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = await ReadProblemAsync(response);
        Assert.Equal(InvalidResetType, doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task AssertInvalidSessionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var doc = await ReadProblemAsync(response);
        Assert.Equal(InvalidSessionType, doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task<List<RefreshToken>> ReadUserRefreshTokensAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<RefreshToken>().AsNoTracking().Where(t => t.UserId == userId).ToListAsync();
    }

    private static async Task<ApplicationUser> ReadUserAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
    }

    private static async Task SetLockedOutAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
        user.AccessFailedCount = 5;
        await db.SaveChangesAsync();
    }

    private static async Task<int> CountActiveRefreshTokensAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await ReadUserRefreshTokensAsync(factory, userId);
        return rows.Count(t => t.RevokedAt is null && t.ExpiresAt > now);
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R3: token valido + senha nova valida → 200; login com a senha
    // antiga falha, login com a nova funciona.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Valid_token_with_valid_new_password_returns_200_and_only_new_password_logs_in()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-ok");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (linkUserId, token) = ParseLink(link);

            var reset = await ResetAsync(client, linkUserId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            var oldLogin = await LoginAsync(client, email, ValidPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

            var newLogin = await LoginAsync(client, email, NewPassword);
            Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — R7 (caminho de redefinicao): TODAS as familias de refresh token
    // do usuario sao revogadas. Duas sessoes independentes (login duas vezes)
    // e uma terceira familia com rotacao feita (A0 → A1, com A0 ja revogado e
    // dentro da janela de graca de 30s) — nenhuma pode sobreviver ao reset.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Reset_revokes_every_refresh_family_of_the_user_including_rotated_ones_inside_grace_window()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("reset-revoga");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);

            // Sessao 1 (familia F1): login simples.
            var sessionOneCookie = await LoginAndGetRefreshCookieAsync(client, email, ValidPassword);

            // Sessao 2 (familia F2): segundo login, independente.
            var sessionTwoCookie = await LoginAndGetRefreshCookieAsync(client, email, ValidPassword);

            // Sessao 3 (familia F3): login + rotacao. O cookie antigo (F3-A0)
            // fica revogado, mas ainda dentro da janela de graca de 30s — e o
            // novo (F3-A1) e o token ativo da familia.
            var sessionThreeOld = await LoginAndGetRefreshCookieAsync(client, email, ValidPassword);
            var rotate = await RefreshAsync(client, sessionThreeOld);
            Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
            var sessionThreeNew = ExtractRefreshCookie(rotate);
            Assert.False(string.IsNullOrEmpty(sessionThreeNew));

            Assert.True(await CountActiveRefreshTokensAsync(factory, userId) >= 3);

            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);
            var reset = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            // Nenhuma linha ativa restou para o usuario.
            Assert.Equal(0, await CountActiveRefreshTokensAsync(factory, userId));

            // Todas as sessoes sao recusadas, inclusive o cookie revogado
            // dentro da janela de graca (a entrada do cache foi invalidada).
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionOneCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionTwoCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionThreeOld));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionThreeNew!));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2b — R7 + condicao de corrida (RefreshTokenRevoker): refresh e
    // reset disparados ao mesmo tempo, varias rodadas. Qualquer que seja a
    // ordem, ao final nao pode restar nenhum refresh token ativo do usuario
    // (um filho criado no meio da rotacao nao pode sobreviver ao reset).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Concurrent_refresh_and_reset_never_leave_an_active_refresh_token_behind()
    {
        for (var round = 1; round <= ConcurrentRounds; round++)
        {
            await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
            using var client = CreateClientWithManualCookies(factory);
            var email = UniqueEmail($"reset-race-{round}");

            try
            {
                var userId = await RegisterAndConfirmAsync(factory, client, email);
                var refreshCookie = await LoginAndGetRefreshCookieAsync(client, email, ValidPassword);
                var link = await RequestResetLinkAsync(factory, client, userId, email);
                var (_, token) = ParseLink(link);

                var refreshTask = RefreshAsync(client, refreshCookie);
                var resetTask = ResetAsync(client, userId.ToString(), token, NewPassword);
                await Task.WhenAll(refreshTask, resetTask);

                var refresh = await refreshTask;
                var reset = await resetTask;

                Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
                // Refresh pode ter ganhado (200) ou perdido (401) a corrida; nunca 500.
                Assert.True(
                    refresh.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized,
                    $"Rodada {round}: refresh respondeu {(int)refresh.StatusCode}");

                Assert.Equal(0, await CountActiveRefreshTokensAsync(factory, userId));
            }
            finally
            {
                await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // Caso 3 — R4: token ja usado (reset bem-sucedido) nao funciona de novo.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Already_used_token_returns_400_invalid_or_expired_reset_link()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-usado");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            var first = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

            var second = await ResetAsync(client, userId.ToString(), token, "Outra-Senha#2028-C3");
            await AssertInvalidResetLinkAsync(second);

            // A senha que valeu continua sendo a do primeiro reset.
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, email, "Outra-Senha#2028-C3")).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — R4: token expirado → 400 invalid-or-expired-reset-link. Usa a
    // fabrica com TokenLifespan de 2s (so no teste); espera 3s reais.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Expired_token_returns_400_invalid_or_expired_reset_link()
    {
        await using var factory = new ShortResetTokenFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-expira");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            await Task.Delay(ShortResetTokenFactory.TestTokenLifespan + TimeSpan.FromSeconds(1));

            var reset = await ResetAsync(client, userId.ToString(), token, NewPassword);
            await AssertInvalidResetLinkAsync(reset);

            // Senha nao muda.
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, ValidPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — senha fraca → 400 ValidationProblemDetails; senha nao muda; o
    // MESMO token continua valido numa tentativa seguinte (M8, nao consumido).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Weak_new_password_returns_validation_400_and_token_is_not_consumed()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-fraca");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            var weak = await ResetAsync(client, userId.ToString(), token, WeakPassword);
            Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
            using (var doc = await ReadProblemAsync(weak))
            {
                Assert.True(doc.RootElement.TryGetProperty("errors", out var errors));
                Assert.True(errors.EnumerateObject().Any(), "ValidationProblemDetails deve trazer ao menos um erro.");
                Assert.NotEqual(InvalidResetType, doc.RootElement.GetProperty("type").GetString());
            }

            // Senha antiga continua valendo.
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, ValidPassword)).StatusCode);

            // O mesmo token ainda funciona com senha valida.
            var retry = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 6 — userId malformado e userId inexistente produzem a MESMA resposta
    // (type, title e detail identicos), sem diferenciacao.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Malformed_user_id_and_unknown_user_id_return_the_same_400_problem()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        var malformed = await ResetAsync(client, "nao-e-um-guid", "AAAA", NewPassword);
        var unknown = await ResetAsync(client, Guid.NewGuid().ToString(), "AAAA", NewPassword);

        await AssertInvalidResetLinkAsync(malformed);
        await AssertInvalidResetLinkAsync(unknown);

        using var malformedDoc = await ReadProblemAsync(malformed);
        using var unknownDoc = await ReadProblemAsync(unknown);
        foreach (var property in new[] { "type", "title", "detail", "status" })
        {
            Assert.Equal(
                unknownDoc.RootElement.GetProperty(property).ToString(),
                malformedDoc.RootElement.GetProperty(property).ToString());
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7a — B2: conta nao verificada, redefinicao bem-sucedida confirma o
    // e-mail (EmailConfirmed vira true).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Successful_reset_confirms_email_of_an_unverified_account()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-b2");

        try
        {
            var userId = await RegisterAsync(client, email);
            Assert.False((await ReadUserAsync(factory, userId)).EmailConfirmed);

            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            var reset = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            Assert.True((await ReadUserAsync(factory, userId)).EmailConfirmed);
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7b — I6: conta bloqueada (lockout ativo) → redefinicao limpa o
    // lockout; login com a nova senha funciona na hora, sem esperar expirar.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Successful_reset_clears_lockout_so_new_password_logs_in_immediately()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-lockout");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            await SetLockedOutAsync(factory, userId);

            // Pre-condicao: bloqueada de fato (login ate com a senha certa e recusado).
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, email, ValidPassword)).StatusCode);

            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            var reset = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            var user = await ReadUserAsync(factory, userId);
            Assert.Null(user.LockoutEnd);
            Assert.Equal(0, user.AccessFailedCount);

            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 8 — R8: nenhuma senha, token ou link em log no fluxo de redefinicao,
    // inclusive na tentativa com senha fraca e no sucesso. Sanidade: o
    // sucesso e o job logaram algo.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Reset_flow_never_logs_password_token_or_link()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset-logs");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var link = await RequestResetLinkAsync(factory, client, userId, email);
            var (_, token) = ParseLink(link);

            var weak = await ResetAsync(client, userId.ToString(), token, WeakPassword);
            Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

            var reset = await ResetAsync(client, userId.ToString(), token, NewPassword);
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

            var entries = factory.Logs.Entries;

            // Sanidade: a captura recebeu linhas do fluxo (senao as asercoes abaixo seriam vazias).
            Assert.Contains(entries, line => line.Contains("E-mail de redefinição de senha enviado"));

            Assert.All(entries, line => Assert.DoesNotContain(ValidPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(NewPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(WeakPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(token, line));
            Assert.All(entries, line => Assert.DoesNotContain(link, line));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }
}
