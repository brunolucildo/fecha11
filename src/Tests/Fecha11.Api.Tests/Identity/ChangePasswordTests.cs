using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fabrica com captura de logs em memoria e JWT de teste configurado (login
/// precisa do JWT_SIGNING_KEY). Mesmo padrao de <see cref="CapturingRegistrationFactory"/>,
/// mas com a chave JWT para permitir login real antes da troca de senha.
/// </summary>
public sealed class ChangePasswordLogCapturingFactory : WebApplicationFactory<Program>
{
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(Logs);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Logs.Dispose();
        }
    }
}

/// <summary>
/// Testes da Fatia 3 da spec 0004 (`.plans/0004-password-recovery-change-plan.md`):
/// <c>POST /api/v1/auth/change-password</c> (troca autenticada, R5/R6/R7 caminho
/// de troca). Contra Postgres real, mesmo padrao de <c>PasswordResetTests</c>:
/// sessoes criadas pelo login real (cookie <c>fecha11_refresh</c> + access token
/// Bearer), cliente sem cookie automatico para controlar exatamente qual cookie
/// chega ao servidor.
/// </summary>
public sealed class ChangePasswordTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string ChangePath = "/api/v1/auth/change-password";
    private const string RefreshCookieName = "fecha11_refresh";
    private const string InvalidSessionType = "https://fecha11.app/errors/invalid-session";
    private const string IncorrectCurrentType = "https://fecha11.app/errors/incorrect-current-password";

    private const string NewPassword = "Nova-Senha#2027-B2";
    private const string WrongCurrentPassword = "Senha-Errada#2026-Z9";
    private const string WeakPassword = "fraca";

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Registra e confirma o e-mail pelo fluxo real (registro → job → link → confirm-email).</summary>
    private static async Task<Guid> RegisterAndConfirmAsync(WebApplicationFactory<Program> factory, HttpClient client, string email)
    {
        using var register = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Troca Senha",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        using var body = await register.Content.ReadFromJsonAsync<JsonDocument>();
        var userId = Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);

        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));

        var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        return userId;
    }

    /// <summary>Cliente sem cookie automatico: so o cookie que o teste envia chega ao servidor.</summary>
    private static HttpClient CreateClientWithManualCookies(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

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

    /// <summary>Sessao real: cookie de refresh e access token (Bearer) devolvidos pelo login.</summary>
    private sealed record Session(string RefreshCookie, string AccessToken);

    private static async Task<Session> LoginAsync(HttpClient client, string email, string password)
    {
        using var response = await client.PostAsJsonAsync(LoginPath, new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var cookie = ExtractRefreshCookie(response);
        Assert.False(string.IsNullOrEmpty(cookie));

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        var accessToken = body!.RootElement.GetProperty("accessToken").GetString()!;
        return new Session(cookie!, accessToken);
    }

    private static async Task<HttpResponseMessage> LoginRawAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync(LoginPath, new { email, password });

    private static async Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshCookieValue)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RefreshPath);
        request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookieValue}");
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Chamada de troca. <paramref name="accessToken"/> vai como Bearer (null = sem
    /// autenticacao); <paramref name="refreshCookie"/> vai como cookie (null = sem cookie).
    /// </summary>
    private static async Task<HttpResponseMessage> ChangeAsync(
        HttpClient client,
        string? accessToken,
        string? refreshCookie,
        string currentPassword,
        string newPassword,
        string? confirmation = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ChangePath)
        {
            Content = JsonContent.Create(new
            {
                currentPassword,
                newPassword,
                newPasswordConfirmation = confirmation ?? newPassword,
            }),
        };

        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (refreshCookie is not null)
        {
            request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookie}");
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task AssertInvalidSessionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var doc = await ReadProblemAsync(response);
        Assert.Equal(InvalidSessionType, doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task AssertIncorrectCurrentPasswordAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = await ReadProblemAsync(response);
        Assert.Equal(IncorrectCurrentType, doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task<ApplicationUser> ReadUserAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
    }

    private static async Task<int> CountActiveRefreshTokensAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        var now = DateTimeOffset.UtcNow;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var rows = await db.Set<RefreshToken>().AsNoTracking().Where(t => t.UserId == userId).ToListAsync();
        return rows.Count(t => t.RevokedAt is null && t.ExpiresAt > now);
    }

    /// <summary>Simula o fim do lockout (sem esperar os 5 minutos reais).</summary>
    private static async Task ExpireLockoutAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.LockoutEnd = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R5/R7: senha atual certa + nova valida → 200. Outras familias
    // (logins independentes e uma familia com rotacao feita, A0 → A1) sao
    // revogadas; a sessao que fez a troca (mesmo cookie apresentado) continua
    // rotacionando. Login com a senha antiga falha; com a nova funciona.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Correct_current_password_returns_200_revokes_other_sessions_and_keeps_current_one_working()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-ok");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);

            var sessionOther = await LoginAsync(client, email, ValidPassword);
            var sessionAnotherDevice = await LoginAsync(client, email, ValidPassword);

            // Familia com rotacao: login → refresh (A0 revogado, dentro da janela de graca, A1 ativo).
            var rotatedOld = await LoginAsync(client, email, ValidPassword);
            var rotate = await RefreshAsync(client, rotatedOld.RefreshCookie);
            Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
            var rotatedNewCookie = ExtractRefreshCookie(rotate);
            Assert.False(string.IsNullOrEmpty(rotatedNewCookie));

            // Sessao que faz a troca.
            var current = await LoginAsync(client, email, ValidPassword);

            Assert.True(await CountActiveRefreshTokensAsync(factory, userId) >= 4);

            var change = await ChangeAsync(client, current.AccessToken, current.RefreshCookie, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);

            // Somente a familia da sessao atual sobrevive: 1 linha ativa.
            Assert.Equal(1, await CountActiveRefreshTokensAsync(factory, userId));

            // Outras sessoes recusadas (inclusive o cookie revogado dentro da janela de graca e o filho ativo).
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionOther.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionAnotherDevice.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, rotatedOld.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, rotatedNewCookie!));

            // A sessao atual continua funcionando: o refresh dela ainda rotaciona.
            var stillWorking = await RefreshAsync(client, current.RefreshCookie);
            Assert.Equal(HttpStatusCode.OK, stillWorking.StatusCode);

            // Senha: so a nova vale.
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginRawAsync(client, email, ValidPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — senha atual errada → 400 incorrect-current-password; nada muda
    // (senha continua a mesma, sessao continua ativa) e AccessFailedCount sobe.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Wrong_current_password_returns_400_incorrect_and_changes_nothing()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-errada");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var session = await LoginAsync(client, email, ValidPassword);

            var before = await ReadUserAsync(factory, userId);
            Assert.Equal(0, before.AccessFailedCount);

            var change = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, WrongCurrentPassword, NewPassword);
            await AssertIncorrectCurrentPasswordAsync(change);

            var after = await ReadUserAsync(factory, userId);
            Assert.Equal(1, after.AccessFailedCount);

            // Senha antiga continua valendo; a nova nao.
            Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(client, email, ValidPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginRawAsync(client, email, NewPassword)).StatusCode);

            // Sessao original continua ativa (nada foi revogado).
            Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, session.RefreshCookie)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 3 — I3: senha atual errada repetida ate o lockout → mesmo a senha
    // CORRETA e recusada (400 incorrect-current-password) enquanto o lockout
    // estiver ativo; depois de expirar, a troca com a senha certa funciona.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Repeated_wrong_current_password_locks_out_and_correct_password_is_refused_until_lockout_expires()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-lockout");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var session = await LoginAsync(client, email, ValidPassword);

            // Limite padrao do Identity: 5 tentativas falhas (MaxFailedAccessAttempts).
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                await AssertIncorrectCurrentPasswordAsync(
                    await ChangeAsync(client, session.AccessToken, session.RefreshCookie, WrongCurrentPassword, NewPassword));
            }

            var locked = await ReadUserAsync(factory, userId);
            Assert.True(locked.LockoutEnd is not null && locked.LockoutEnd > DateTimeOffset.UtcNow, "Lockout deveria estar ativo apos 5 falhas.");

            // Senha CORRETA ainda e recusada durante o lockout (I3).
            await AssertIncorrectCurrentPasswordAsync(
                await ChangeAsync(client, session.AccessToken, session.RefreshCookie, ValidPassword, NewPassword));

            // Nada trocou durante o lockout.
            using (var scope = factory.Services.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = await userManager.FindByEmailAsync(email);
                Assert.True(await userManager.CheckPasswordAsync(user!, ValidPassword));
            }

            // Lockout expira: a troca com a senha certa passa.
            await ExpireLockoutAsync(factory, userId);

            var afterExpiry = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, afterExpiry.StatusCode);

            Assert.Equal(0, (await ReadUserAsync(factory, userId)).AccessFailedCount);
            Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — nova senha fraca → 400 ValidationProblemDetails; nada muda.
    // Confirmacao divergente tambem → 400 ValidationProblemDetails.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Weak_new_password_and_mismatched_confirmation_return_400_validation_and_change_nothing()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-fraca");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var session = await LoginAsync(client, email, ValidPassword);

            var weak = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, ValidPassword, WeakPassword);
            Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
            using (var doc = await ReadProblemAsync(weak))
            {
                Assert.True(doc.RootElement.TryGetProperty("errors", out _), "ValidationProblemDetails deveria trazer 'errors'.");
            }

            var mismatch = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, ValidPassword, NewPassword, confirmation: "Outra-Senha#2028-C3");
            Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
            using (var doc = await ReadProblemAsync(mismatch))
            {
                Assert.True(doc.RootElement.TryGetProperty("errors", out var errors), "ValidationProblemDetails deveria trazer 'errors'.");
                Assert.True(errors.TryGetProperty("NewPasswordConfirmation", out _), "Erro deveria apontar NewPasswordConfirmation.");
            }

            // Nada mudou: senha antiga valida, sessao ativa, sem contagem de falha.
            Assert.Equal(0, (await ReadUserAsync(factory, userId)).AccessFailedCount);
            Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(client, email, ValidPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, session.RefreshCookie)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — sem Authorization: Bearer → 401 (nada e trocado).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Without_bearer_token_returns_401_and_changes_nothing()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-anonimo");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var session = await LoginAsync(client, email, ValidPassword);

            var response = await ChangeAsync(client, accessToken: null, session.RefreshCookie, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(client, email, ValidPassword)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginRawAsync(client, email, NewPassword)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 6 — sem cookie de refresh na troca → 200, mas revoga TODAS as
    // familias do usuario (fail-closed, borda documentada no plano).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Missing_refresh_cookie_returns_200_and_revokes_every_family_including_the_caller()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-sem-cookie");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var sessionA = await LoginAsync(client, email, ValidPassword);
            var sessionB = await LoginAsync(client, email, ValidPassword);

            var change = await ChangeAsync(client, sessionA.AccessToken, refreshCookie: null, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);

            Assert.Equal(0, await CountActiveRefreshTokensAsync(factory, userId));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionA.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionB.RefreshCookie));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7 — I4: cookie de refresh de OUTRA conta → ignorado; revoga tudo
    // do usuario que troca. A outra conta nao e afetada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Refresh_cookie_of_another_account_is_ignored_and_revokes_all_families_of_the_caller()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var emailX = UniqueEmail("change-x");
        var emailY = UniqueEmail("change-y");

        try
        {
            var userX = await RegisterAndConfirmAsync(factory, client, emailX);
            await RegisterAndConfirmAsync(factory, client, emailY);

            var xSessionOne = await LoginAsync(client, emailX, ValidPassword);
            var xSessionTwo = await LoginAsync(client, emailX, ValidPassword);
            var ySession = await LoginAsync(client, emailY, ValidPassword);

            // X troca a senha apresentando o cookie de Y.
            var change = await ChangeAsync(client, xSessionOne.AccessToken, ySession.RefreshCookie, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);

            Assert.Equal(0, await CountActiveRefreshTokensAsync(factory, userX));
            await AssertInvalidSessionAsync(await RefreshAsync(client, xSessionOne.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, xSessionTwo.RefreshCookie));

            // Conta Y intacta: a sessao dela continua rotacionando.
            Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, ySession.RefreshCookie)).StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, emailX, emailY);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7b — I4: cookie forjado (nao corresponde a nenhuma linha) → mesmo
    // comportamento do cookie ausente: 200 e revoga todas as familias.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forged_refresh_cookie_is_ignored_and_revokes_all_families()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-forjado");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var sessionA = await LoginAsync(client, email, ValidPassword);
            var sessionB = await LoginAsync(client, email, ValidPassword);

            var change = await ChangeAsync(client, sessionA.AccessToken, "cookie-forjado-nao-existe-no-banco", ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, change.StatusCode);

            Assert.Equal(0, await CountActiveRefreshTokensAsync(factory, userId));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionA.RefreshCookie));
            await AssertInvalidSessionAsync(await RefreshAsync(client, sessionB.RefreshCookie));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 8 — R8: nenhuma senha (atual, nova, errada), nem o cookie de
    // refresh, aparece em qualquer linha de log durante troca com sucesso e
    // troca com senha errada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Change_password_never_logs_passwords_or_refresh_token()
    {
        await using var factory = new ChangePasswordLogCapturingFactory();
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("change-logs");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var session = await LoginAsync(client, email, ValidPassword);

            var wrong = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, WrongCurrentPassword, NewPassword);
            await AssertIncorrectCurrentPasswordAsync(wrong);

            var ok = await ChangeAsync(client, session.AccessToken, session.RefreshCookie, ValidPassword, NewPassword);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

            var entries = factory.Logs.Entries;
            Assert.NotEmpty(entries);

            Assert.All(entries, line => Assert.DoesNotContain(ValidPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(NewPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(WrongCurrentPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(session.RefreshCookie, line));
            Assert.All(entries, line => Assert.DoesNotContain(session.AccessToken, line));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }
}
