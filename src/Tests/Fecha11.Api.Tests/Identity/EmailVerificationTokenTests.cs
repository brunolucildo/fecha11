using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fábrica própria destes testes: ambiente Development, Hangfire sem servidor
/// de polling, logs capturados em <c>Trace</c> (reaproveita
/// <see cref="CapturingLoggerProvider"/>) e, opcionalmente, um
/// <c>TokenLifespan</c> de teste para o provider "EmailConfirmation" — só
/// para provar expiração real sem esperar 24h. Produção continua com 24h.
/// </summary>
public sealed class TokenProofFactory(TimeSpan? tokenLifespan) : WebApplicationFactory<Program>
{
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(Logs);
        });

        if (tokenLifespan is { } lifespan)
        {
            // ConfigureTestServices roda depois do ConfigureServices do Program,
            // então este Configure soma por cima do 24h de produção.
            builder.ConfigureTestServices(services =>
                services.Configure<EmailConfirmationTokenProviderOptions>(options =>
                    options.TokenLifespan = lifespan));
        }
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
/// Provas de segurança do token de confirmação de e-mail (spec 0002, R8 e
/// R5): o token nunca aparece em log, e um token realmente expirado é
/// recusado com a mesma mensagem genérica de "link inválido ou expirado".
/// </summary>
public sealed class EmailVerificationTokenTests
{
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string ResendPath = "/api/v1/auth/resend-verification";
    private const string RegisterPath = "/api/v1/auth/register";

    private static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Token Teste",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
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
    // Prova 1 — R8: o token de confirmação (nas duas codificações: Base64
    // padrão do Identity e Base64Url do link) e o próprio link nunca aparecem
    // em nenhuma linha de log, em todos os níveis, durante envio, confirmação
    // e reenvio. Sanidade: a captura recebeu as linhas do job de envio.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Verification_token_and_link_never_appear_in_any_log_line()
    {
        await using var factory = new TokenProofFactory(tokenLifespan: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("log-token");

        try
        {
            var userId = await RegisterAsync(client, email);

            // Envio inicial: gera o token dentro do job (R4).
            await RunSendVerificationJobAsync(factory, userId);
            var firstLink = GetLastLink(factory, email);
            var (_, firstToken) = ParseLink(firstLink);

            // Reenvio: gira o SecurityStamp e gera um segundo token.
            var resend = await client.PostAsJsonAsync(ResendPath, new { email });
            Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);
            await RunSendVerificationJobAsync(factory, userId);
            var secondLink = GetLastLink(factory, email);
            var (_, secondToken) = ParseLink(secondLink);
            Assert.NotEqual(firstToken, secondToken);

            // Tentativa com token adulterado ANTES da confirmação (conta ainda não
            // verificada), depois a confirmação com o token válido.
            var tampered = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = secondToken + "AAAA" });
            await AssertInvalidLinkProblemAsync(tampered);

            var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = secondToken });
            Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

            // Formas em que o token poderia vazar: Base64Url (link) e Base64 padrão (Identity).
            var secrets = new[]
            {
                firstToken,
                secondToken,
                Convert.ToBase64String(WebEncoders.Base64UrlDecode(firstToken)),
                Convert.ToBase64String(WebEncoders.Base64UrlDecode(secondToken)),
                firstLink,
                secondLink,
            };

            var logs = factory.Logs.Entries;

            // Sanidade: o job de envio realmente logou (senão o teste passaria vazio).
            Assert.Contains(logs, line => line.Contains("E-mail de verificação enviado", StringComparison.Ordinal));
            Assert.Contains(logs, line => line.Contains(nameof(SendVerificationEmailJob), StringComparison.Ordinal));

            foreach (var line in logs)
            {
                foreach (var secret in secrets)
                {
                    Assert.DoesNotContain(secret, line, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Prova 2 — token realmente expirado (não só malformado): com TokenLifespan
    // de 200ms só neste teste, o token gerado e confirmado depois de 1s volta
    // como 400 "link inválido ou expirado", e a conta continua não verificada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Expired_verification_token_returns_400_generic_problem_and_keeps_account_unverified()
    {
        await using var factory = new TokenProofFactory(tokenLifespan: TimeSpan.FromMilliseconds(200));
        using var client = factory.CreateClient();
        var email = UniqueEmail("expirado");

        try
        {
            // Sanidade: o override do teste de fato chegou ao provider (senão o teste não prova nada).
            var lifespan = factory.Services
                .GetRequiredService<IOptions<EmailConfirmationTokenProviderOptions>>()
                .Value.TokenLifespan;
            Assert.Equal(TimeSpan.FromMilliseconds(200), lifespan);

            var userId = await RegisterAsync(client, email);
            await RunSendVerificationJobAsync(factory, userId);
            var (_, token) = ParseLink(GetLastLink(factory, email));

            // Espera bem além do TokenLifespan de 200ms.
            await Task.Delay(TimeSpan.FromSeconds(1));

            var response = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });

            await AssertInvalidLinkProblemAsync(response);
            Assert.False(await IsEmailConfirmedAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }
}
