using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fatia 1 da spec 0004 (`.plans/0004-password-recovery-change-plan.md`):
/// "Esqueci minha senha" — endpoint <c>forgot-password</c>, job de envio,
/// fake sender de Development, throttle de 60s por e-mail e piso de tempo de
/// resposta de 200ms. Contra Postgres real. Cobre R1 e R2 da spec 0004.
/// </summary>
public sealed class PasswordResetRequestTests
{
    private const string ForgotPath = "/api/v1/auth/forgot-password";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string RegisterPath = "/api/v1/auth/register";
    private const string DevLastResetPath = "/api/v1/dev/last-password-reset-email";

    // Piso fixo de 200ms (plano, "Decisões", achado I2). Margem de 10ms só
    // para absorver a granularidade do relógio do Stopwatch.
    private const long MinimumResponseMs = 190;

    private static readonly Regex Base64UrlPattern = new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    private static object RegisterPayload(string email) => new
    {
        fullName = "Redefinicao Teste",
        email,
        password = ValidPassword,
        passwordConfirmation = ValidPassword,
    };

    private static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, RegisterPayload(email));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);
    }

    /// <summary>Confirma o e-mail da conta recém-criada (caminho da spec 0002), para o cenário "conta verificada".</summary>
    private static async Task VerifyEmailAsync(WebApplicationFactory<Program> factory, HttpClient client, Guid userId, string email)
    {
        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));
        var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.True(await IsEmailConfirmedAsync(factory, userId));
    }

    /// <summary>Executa o job de envio de redefinição diretamente (sem polling do Hangfire), resolvido pelo DI.</summary>
    private static async Task RunSendPasswordResetJobAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<SendPasswordResetEmailJob>(scope.ServiceProvider);
        await job.ExecuteAsync(userId, CancellationToken.None);
    }

    private static bool TryGetResetLink(WebApplicationFactory<Program> factory, string email, out string link)
    {
        var sender = factory.Services.GetRequiredService<FakePasswordResetEmailSender>();
        return sender.TryGetLastLink(email, out link);
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R1: conta existente e verificada → 202, job enfileirado, link
    // capturado pelo fake sender, token Base64Url e userId do link correto.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_for_existing_verified_account_returns_202_and_captures_base64url_link()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("reset");

        try
        {
            var userId = await RegisterAsync(client, email);
            await VerifyEmailAsync(factory, client, userId, email);

            var response = await client.PostAsJsonAsync(ForgotPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            Assert.False(TryGetResetLink(factory, email, out _));

            await RunSendPasswordResetJobAsync(factory, userId);

            Assert.True(TryGetResetLink(factory, email, out var link));
            Assert.StartsWith("http://localhost:3000/redefinir-senha?", link);

            var (linkUserId, token) = ParseLink(link);
            Assert.Equal(userId, linkUserId);
            Assert.Matches(Base64UrlPattern, token);
            Assert.DoesNotContain('+', token);
            Assert.DoesNotContain('/', token);
            Assert.DoesNotContain('=', token);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — R2: e-mail inexistente → mesmo 202, nenhum job enfileirado
    // para conta alguma, nenhum link capturado para esse e-mail.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_for_nonexistent_email_returns_same_202_and_no_link()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("naoexiste");

        var response = await client.PostAsJsonAsync(ForgotPath, new { email });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(TryGetResetLink(factory, email, out _));

        // Endpoint de dev também responde 404 para esse e-mail (nada foi "enviado").
        var dev = await client.GetAsync($"{DevLastResetPath}?to={Uri.EscapeDataString(email)}");
        Assert.Equal(HttpStatusCode.NotFound, dev.StatusCode);
    }

    // ---------------------------------------------------------------------
    // Caso 3 — B2 (decisão do Bruno): conta existente mas NÃO verificada →
    // mesmo 202, e o link é enviado normalmente (sem bloqueio, sem branch
    // diferente).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_for_existing_unverified_account_returns_202_and_sends_link()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("naoverif");

        try
        {
            var userId = await RegisterAsync(client, email);
            Assert.False(await IsEmailConfirmedAsync(factory, userId));

            var response = await client.PostAsJsonAsync(ForgotPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            await RunSendPasswordResetJobAsync(factory, userId);

            Assert.True(TryGetResetLink(factory, email, out var link));
            var (linkUserId, _) = ParseLink(link);
            Assert.Equal(userId, linkUserId);

            // O pedido não confirma nem altera o e-mail (só a redefinição bem-sucedida confirma, Fatia 2).
            Assert.False(await IsEmailConfirmedAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — throttle de 60s por e-mail: a segunda chamada imediata responde
    // 202, mas não gira o SecurityStamp nem enfileira um novo job.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Second_forgot_password_within_60_seconds_is_throttled_and_does_not_rotate_stamp_or_enqueue()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("throttle");

        try
        {
            var userId = await RegisterAsync(client, email);
            var originalStamp = await ReadSecurityStampAsync(factory, email);

            var first = await client.PostAsJsonAsync(ForgotPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
            var stampAfterFirst = await ReadSecurityStampAsync(factory, email);
            Assert.NotEqual(originalStamp, stampAfterFirst);

            var second = await client.PostAsJsonAsync(ForgotPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);

            Assert.Equal(stampAfterFirst, await ReadSecurityStampAsync(factory, email));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — R2 (tempo de resposta): todos os branches (existe, não existe,
    // throttled) levam pelo menos o piso de 200ms, medido na chamada HTTP.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_response_time_is_at_least_200ms_in_every_branch()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("tempo");

        try
        {
            await RegisterAsync(client, email);

            // Branch "e-mail existe" (primeira chamada, gira stamp e enfileira).
            var existsElapsed = await MeasureAsync(client, email);

            // Branch "throttled" (segunda chamada imediata para o mesmo e-mail).
            var throttledElapsed = await MeasureAsync(client, email);

            // Branch "e-mail não existe".
            var missingElapsed = await MeasureAsync(client, UniqueEmail("tempo-inexistente"));

            // Branch "e-mail vazio" (early return antes de qualquer consulta).
            var emptyElapsed = await MeasureAsync(client, "");

            Assert.True(existsElapsed >= MinimumResponseMs, $"branch 'existe' levou {existsElapsed}ms");
            Assert.True(throttledElapsed >= MinimumResponseMs, $"branch 'throttled' levou {throttledElapsed}ms");
            Assert.True(missingElapsed >= MinimumResponseMs, $"branch 'não existe' levou {missingElapsed}ms");
            Assert.True(emptyElapsed >= MinimumResponseMs, $"branch 'vazio' levou {emptyElapsed}ms");
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    private static async Task<long> MeasureAsync(HttpClient client, string email)
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await client.PostAsJsonAsync(ForgotPath, new { email });
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return stopwatch.ElapsedMilliseconds;
    }

    // ---------------------------------------------------------------------
    // Caso 6 — R2 / nenhuma senha nem token em log: o fluxo completo (pedido,
    // job, link) não grava a senha, o token nem o link em nenhuma linha de log.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forgot_password_flow_never_logs_password_token_or_link()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("logs");

        try
        {
            var userId = await RegisterAsync(client, email);
            await VerifyEmailAsync(factory, client, userId, email);

            var response = await client.PostAsJsonAsync(ForgotPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

            await RunSendPasswordResetJobAsync(factory, userId);
            Assert.True(TryGetResetLink(factory, email, out var link));
            var (_, token) = ParseLink(link);

            var entries = factory.Logs.Entries;

            // Sanidade: o job realmente rodou e logou (senão a asserção abaixo seria vazia).
            Assert.Contains(entries, line => line.Contains("E-mail de redefinição de senha enviado"));

            Assert.All(entries, line => Assert.DoesNotContain(ValidPassword, line));
            Assert.All(entries, line => Assert.DoesNotContain(token, line));
            Assert.All(entries, line => Assert.DoesNotContain(link, line));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7 — endpoint de dev: só mapeado em Development; fora dele, 404 e o
    // fake sender não está registrado.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Dev_last_password_reset_route_is_not_mapped_outside_development()
    {
        await using var factory = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"{DevLastResetPath}?to=alguem@exemplo.com");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(factory.Services.GetService<FakePasswordResetEmailSender>());
        Assert.IsType<ResendPasswordResetEmailSender>(
            factory.Services.GetRequiredService<IPasswordResetEmailSender>());
    }

    // ---------------------------------------------------------------------
    // Caso 8 — dev endpoint devolve o link capturado (200) para o e-mail certo.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Dev_last_password_reset_route_returns_captured_link_in_development()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("devlink");

        try
        {
            var userId = await RegisterAsync(client, email);
            await RunSendPasswordResetJobAsync(factory, userId);

            var response = await client.GetAsync($"{DevLastResetPath}?to={Uri.EscapeDataString(email)}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            var resetLink = body!.RootElement.GetProperty("resetLink").GetString();
            Assert.True(TryGetResetLink(factory, email, out var expectedLink));
            Assert.Equal(expectedLink, resetLink);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }
}
