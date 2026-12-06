using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Reverificação das correções da Fatia 2 (spec 0002) apontadas no ciclo de
/// teste: job resolvível pelo DI do host (bug 1), <c>ForwardLimit = 2</c>
/// contra cadeia forjada de <c>X-Forwarded-For</c> (bug 2) e <c>userId</c>
/// malformado caindo na mesma mensagem genérica (bug 3).
/// </summary>
public sealed class EmailVerificationFixesTests
{
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string ResendPath = "/api/v1/auth/resend-verification";
    private const string RegisterPath = "/api/v1/auth/register";

    private static object RegisterPayload(string email) => new
    {
        fullName = "Verificacao Teste",
        email,
        password = ValidPassword,
        passwordConfirmation = ValidPassword,
    };

    // ---------------------------------------------------------------------
    // Bug 1 — o job está registrado no DI do host: resolve pelo escopo do
    // IServiceProvider (não via ActivatorUtilities) e executa de fato.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Send_verification_job_resolves_from_host_di_scope_and_runs()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("di");

        try
        {
            var registerResponse = await client.PostAsJsonAsync(RegisterPath, RegisterPayload(email));
            Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);
            using var body = await registerResponse.Content.ReadFromJsonAsync<JsonDocument>();
            var userId = Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);

            using var scope = factory.Services.CreateScope();
            var job = scope.ServiceProvider.GetRequiredService<SendVerificationEmailJob>();
            Assert.NotNull(job);

            await job.ExecuteAsync(userId, CancellationToken.None);

            var link = GetLastLink(factory, email);
            Assert.StartsWith("http://localhost:3000/confirmar-email?", link);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Bug 2 — ForwardLimit = 2 (default atual, ver Program.cs): só os DOIS
    // hops mais à direita da cadeia X-Forwarded-For são processados. O IP
    // mais à esquerda (forjado e variável a cada requisição) NÃO vira a chave
    // do rate limit. Cadeia de 3 hops: [forjado variável, meio fixo, direita
    // fixa]; como ForwardLimit = 2, só os dois fixos contam para a partição.
    // Se o forjado fosse processado, cada requisição cairia numa partição
    // diferente e a 6ª não seria limitada.
    // Ajuste (spec 0003, Fatia 1): PermitLimit de AuthEndpoints agora é
    // configurável (appsettings.Development.json = 100); fixado em 5 aqui para
    // o teste continuar provando que a 6ª requisição é rejeitada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forwarded_chain_only_uses_the_two_rightmost_fixed_hops_so_forged_left_ips_do_not_bypass_rate_limit()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null, authEndpointsPermitLimit: 5);
        using var client = factory.CreateClient();

        const string middleHop = "203.0.113.40";
        const string rightmostHop = "203.0.113.50";
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 5; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ResendPath)
            {
                Content = JsonContent.Create(new { email = UniqueEmail("xff") }),
            };
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", $"198.51.100.{i + 1}, {middleHop}, {rightmostHop}");
            statuses.Add((await client.SendAsync(request)).StatusCode);
        }

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.Accepted, status));

        using var sixthRequest = new HttpRequestMessage(HttpMethod.Post, ResendPath)
        {
            Content = JsonContent.Create(new { email = UniqueEmail("xff") }),
        };
        sixthRequest.Headers.TryAddWithoutValidation("X-Forwarded-For", $"192.0.2.99, {middleHop}, {rightmostHop}");
        var sixth = await client.SendAsync(sixthRequest);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
    }

    // ---------------------------------------------------------------------
    // Bug 3 — userId malformado ("not-a-guid") cai na mesma resposta de link
    // inválido, não no 400 de validação automática do model binding.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Malformed_user_id_returns_same_problem_as_invalid_token()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        var malformedUserId = await client.PostAsJsonAsync(ConfirmPath, new { userId = "not-a-guid", token = "AAAAAAAAAAAAAAAAAAAAAAAA" });
        var unknownUserId = await client.PostAsJsonAsync(ConfirmPath, new { userId = Guid.NewGuid(), token = "AAAAAAAAAAAAAAAAAAAAAAAA" });

        var malformedRaw = await malformedUserId.Content.ReadAsStringAsync();
        var unknownRaw = await unknownUserId.Content.ReadAsStringAsync();

        // Mesmo contrato do caso "token inválido": 400 problem+json com type/title fixos.
        await AssertInvalidLinkProblemAsync(malformedUserId);
        await AssertInvalidLinkProblemAsync(unknownUserId);

        using var malformedDoc = JsonDocument.Parse(malformedRaw);
        using var unknownDoc = JsonDocument.Parse(unknownRaw);
        Assert.Equal(unknownDoc.RootElement.GetProperty("type").GetString(), malformedDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal(unknownDoc.RootElement.GetProperty("title").GetString(), malformedDoc.RootElement.GetProperty("title").GetString());
        Assert.Equal(unknownDoc.RootElement.GetProperty("detail").GetString(), malformedDoc.RootElement.GetProperty("detail").GetString());
        Assert.Equal(unknownDoc.RootElement.GetProperty("status").GetInt32(), malformedDoc.RootElement.GetProperty("status").GetInt32());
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
}
