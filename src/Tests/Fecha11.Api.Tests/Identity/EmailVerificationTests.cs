using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fatia 2 da spec 0002 (`.plans/0002-user-registration-email-verification-plan.md`):
/// envio (job Hangfire + fake de Development), confirmação e reenvio de
/// verificação de e-mail, contra Postgres real. Cobre R4, R5, R6 e R9
/// (`.specs/0002-user-registration-email-verification.md`).
/// </summary>
public sealed class EmailVerificationTests
{
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string ResendPath = "/api/v1/auth/resend-verification";
    private const string RegisterPath = "/api/v1/auth/register";
    private const string DevLastEmailPath = "/api/v1/dev/last-email";

    private static readonly Regex Base64UrlPattern = new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled);

    private static object RegisterPayload(string email) => new
    {
        fullName = "Verificacao Teste",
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

    private static async Task AssertInvalidLinkProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.Equal("https://fecha11.app/errors/invalid-or-expired-verification-link", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("Link inválido ou expirado", doc.RootElement.GetProperty("title").GetString());
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R4: cadastro enfileira o job só com userId; o job gera o token
    // na execução, grava o link no fake e o token é Base64Url (sem + / =).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Send_job_generates_base64url_token_and_stores_link_in_fake_sender()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            var userId = await RegisterAsync(client, email);

            // O enfileiramento só carrega o userId — nunca o token (R8, plano "Decisões").
            var storage = factory.Services.GetRequiredService<JobStorage>();
            var queuedArguments = await FindEnqueuedSendJobArgumentsAsync(storage, userId);
            Assert.NotEmpty(queuedArguments);
            // R8/plano: o argumento do job é só o userId (nunca o token).
            // (O CancellationToken aparece como placeholder do Hangfire, não como dado serializado.)
            Assert.All(queuedArguments, args => Assert.Equal(userId.ToString(), args[0], StringComparer.OrdinalIgnoreCase));
            Assert.All(queuedArguments, args => Assert.All(args.Skip(1), arg => Assert.Equal("System.Threading.CancellationToken", arg)));

            // Ainda sem nenhum link: o servidor do Hangfire está desligado nos testes.
            using (var scope = factory.Services.CreateScope())
            {
                var sender = scope.ServiceProvider.GetRequiredService<FakeVerificationEmailSender>();
                Assert.False(sender.TryGetLastLink(email, out _));
            }

            await RunSendVerificationJobAsync(factory, userId);

            var link = GetLastLink(factory, email);
            Assert.StartsWith("http://localhost:3000/confirmar-email?", link);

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
    // Caso 2 — R5: confirmação com token válido → 200 alreadyVerified=false,
    // e EmailConfirmed vira true no banco.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Confirm_email_with_valid_token_returns_200_and_marks_account_verified()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            var userId = await RegisterAsync(client, email);
            await RunSendVerificationJobAsync(factory, userId);
            var (_, token) = ParseLink(GetLastLink(factory, email));

            Assert.False(await IsEmailConfirmedAsync(factory, userId));

            var response = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.False(body!.RootElement.GetProperty("alreadyVerified").GetBoolean());

            Assert.True(await IsEmailConfirmedAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 3 — R9: clique duplicado numa conta já verificada → 200
    // alreadyVerified=true, sem erro.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Confirm_email_clicked_twice_second_click_returns_200_already_verified()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            var userId = await RegisterAsync(client, email);
            await RunSendVerificationJobAsync(factory, userId);
            var (_, token) = ParseLink(GetLastLink(factory, email));

            var first = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

            var second = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            using var body = await second.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.True(body!.RootElement.GetProperty("alreadyVerified").GetBoolean());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — token malformado (não Base64Url) e token inexistente/adulterado
    // → 400 Problem Details com a mensagem única.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Confirm_email_with_malformed_or_unknown_token_returns_400_generic_problem()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            var userId = await RegisterAsync(client, email);

            // Malformado: caracteres fora do alfabeto Base64Url.
            var malformed = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = "!!!nao-e-base64url***" });
            await AssertInvalidLinkProblemAsync(malformed);

            // Bem formado, mas não é um token gerado pelo sistema.
            var unknown = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = "AAAAAAAAAAAAAAAAAAAAAAAA" });
            await AssertInvalidLinkProblemAsync(unknown);

            Assert.False(await IsEmailConfirmedAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — userId inexistente → mesma mensagem 400 (não revela existência).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Confirm_email_with_unknown_user_id_returns_same_generic_400()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(ConfirmPath, new { userId = Guid.NewGuid(), token = "AAAAAAAAAAAAAAAAAAAAAAAA" });

        await AssertInvalidLinkProblemAsync(response);
    }

    // ---------------------------------------------------------------------
    // Caso 6 — R2/R6: resend-verification sempre 202, para conta existente
    // não verificada, conta inexistente, e-mail vazio e e-mail malformado.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Resend_verification_always_returns_202_regardless_of_account_state()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            await RegisterAsync(client, email);

            var existing = await client.PostAsJsonAsync(ResendPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, existing.StatusCode);

            var nonexistent = await client.PostAsJsonAsync(ResendPath, new { email = UniqueEmail("inexistente") });
            Assert.Equal(HttpStatusCode.Accepted, nonexistent.StatusCode);

            var empty = await client.PostAsJsonAsync(ResendPath, new { email = "" });
            Assert.Equal(HttpStatusCode.Accepted, empty.StatusCode);

            var malformed = await client.PostAsJsonAsync(ResendPath, new { email = "nao-e-um-email" });
            Assert.Equal(HttpStatusCode.Accepted, malformed.StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7 — R6: reenvio gira o SecurityStamp e invalida o link anterior.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Resend_invalidates_previous_link_and_new_link_still_works()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            var userId = await RegisterAsync(client, email);
            await RunSendVerificationJobAsync(factory, userId);
            var (_, firstToken) = ParseLink(GetLastLink(factory, email));

            var resend = await client.PostAsJsonAsync(ResendPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);

            await RunSendVerificationJobAsync(factory, userId);
            var (_, secondToken) = ParseLink(GetLastLink(factory, email));

            Assert.NotEqual(firstToken, secondToken);

            var oldLink = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = firstToken });
            await AssertInvalidLinkProblemAsync(oldLink);
            Assert.False(await IsEmailConfirmedAsync(factory, userId));

            var newLink = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = secondToken });
            Assert.Equal(HttpStatusCode.OK, newLink.StatusCode);
            Assert.True(await IsEmailConfirmedAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 8 — throttle de 60s por e-mail: as duas chamadas respondem 202, mas
    // só a primeira gira o SecurityStamp (e portanto enfileira reenvio real).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Second_resend_within_60_seconds_is_throttled_and_does_not_rotate_stamp()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail();

        try
        {
            await RegisterAsync(client, email);
            var originalStamp = await ReadSecurityStampAsync(factory, email);

            var first = await client.PostAsJsonAsync(ResendPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
            var stampAfterFirst = await ReadSecurityStampAsync(factory, email);
            Assert.NotEqual(originalStamp, stampAfterFirst);

            var second = await client.PostAsJsonAsync(ResendPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
            var stampAfterSecond = await ReadSecurityStampAsync(factory, email);

            Assert.Equal(stampAfterFirst, stampAfterSecond);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 9 — fora de Development, /api/v1/dev/last-email não é mapeado (404),
    // e o fake sender nem sequer está registrado.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Dev_last_email_route_is_not_mapped_outside_development()
    {
        await using var factory = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"{DevLastEmailPath}?to=alguem@exemplo.com");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(factory.Services.GetService<FakeVerificationEmailSender>());
        Assert.IsType<ResendVerificationEmailSender>(
            factory.Services.GetRequiredService<IVerificationEmailSender>());
    }

    // ---------------------------------------------------------------------
    // Fail-closed: fora de Development sem RESEND_API_KEY o host não sobe.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Host_fails_to_start_outside_development_without_resend_api_key()
    {
        await using var factory = new VerificationTestFactory("Production", resendApiKey: "");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("RESEND_API_KEY", exception.ToString());
    }

    // ---------------------------------------------------------------------
    // Caso 10 — rate limit por IP: 5 requisições por minuto somadas nos 3
    // endpoints de auth; a 6ª é rejeitada pelo limiter.
    // Ajuste (spec 0003, Fatia 1): o PermitLimit de AuthEndpoints agora é
    // configurável e appsettings.Development.json o sobe para 100; este teste
    // fixa explicitamente 5 (o valor original) para continuar provando o
    // comportamento de "acima do limite configurado é rejeitado".
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Sixth_request_within_a_minute_across_auth_endpoints_is_rate_limited()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null, authEndpointsPermitLimit: 5);
        using var client = factory.CreateClient();

        // 5 requisições aceitas (qualquer status não-limitado): mistura dos 3 endpoints.
        var accepted = new List<HttpStatusCode>
        {
            (await client.PostAsJsonAsync(ResendPath, new { email = UniqueEmail("rl") })).StatusCode,
            (await client.PostAsJsonAsync(ConfirmPath, new { userId = Guid.NewGuid(), token = "AAAA" })).StatusCode,
            (await client.PostAsJsonAsync(RegisterPath, new { })).StatusCode,
            (await client.PostAsJsonAsync(ResendPath, new { email = UniqueEmail("rl") })).StatusCode,
            (await client.PostAsJsonAsync(ConfirmPath, new { userId = Guid.NewGuid(), token = "AAAA" })).StatusCode,
        };
        Assert.All(accepted, status => Assert.NotEqual(HttpStatusCode.TooManyRequests, status));
        Assert.All(accepted, status => Assert.NotEqual(HttpStatusCode.ServiceUnavailable, status));

        // A 6ª, em qualquer um dos endpoints, é rejeitada pelo limiter.
        var sixth = await client.PostAsJsonAsync(RegisterPath, new { });

        // 429 (não 503): o OnRejected de Program.cs força Status429TooManyRequests
        // com Problem Details. Sem ele, RateLimiterOptions.RejectionStatusCode
        // default responderia 503, que é o comportamento que esta correção remove.
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
    }

    // ---------------------------------------------------------------------
    // Caso 11 (Fatia 1 preservada) — coberta por RegistrationTests.cs.
    // ---------------------------------------------------------------------

    private static async Task<List<string[]>> FindEnqueuedSendJobArgumentsAsync(JobStorage storage, Guid userId)
    {
        var monitoring = storage.GetMonitoringApi();
        var total = (int)monitoring.EnqueuedCount("default");
        var found = new List<string[]>();

        for (var from = 0; from < total; from += 100)
        {
            foreach (var entry in monitoring.EnqueuedJobs("default", from, 100))
            {
                var job = entry.Value?.Job;
                if (job?.Type != typeof(SendVerificationEmailJob))
                {
                    continue;
                }

                var args = (job.Args ?? []).Select(arg => arg?.ToString() ?? string.Empty).ToArray();
                if (args.Any(arg => string.Equals(arg, userId.ToString(), StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add(args);
                }
            }
        }

        return found;
    }
}
