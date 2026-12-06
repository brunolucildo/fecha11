using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Identity;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Authorization;

/// <summary>
/// Fatia 3 da spec 0002 (`.plans/0002-user-registration-email-verification-plan.md`):
/// gate de acesso (R7) via <see cref="AuthorizationGateTestFactory"/> +
/// <see cref="TestAuthHandler"/> + <see cref="EmailVerifiedProbeController"/>.
/// Cada caso usa sua própria fábrica (host isolado) e limpa os usuários criados.
/// </summary>
public sealed class EmailVerifiedGateTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string ProbePath = "/api/v1/_test/email-verified-probe";
    private const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";

    [Fact]
    public async Task Unverified_authenticated_user_gets_403_with_email_not_verified_problem_details()
    {
        await using var factory = new AuthorizationGateTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("gate-unverified");

        try
        {
            var userId = await RegisterAsync(client, email);

            using var request = ProbeRequest(userId);
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(EmailNotVerifiedType, problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(403, problem.RootElement.GetProperty("status").GetInt32());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    [Fact]
    public async Task Verified_user_gets_200_after_real_confirmation_flow()
    {
        await using var factory = new AuthorizationGateTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("gate-verified");

        try
        {
            var userId = await RegisterAsync(client, email);
            await ConfirmEmailAsync(client, factory, userId, email);

            using var request = ProbeRequest(userId);
            using var response = await client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    [Fact]
    public async Task Anonymous_request_without_auth_header_is_rejected()
    {
        await using var factory = new AuthorizationGateTestFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbePath);

        // Sem header, TestAuthHandler devolve NoResult -> sem principal -> challenge (401).
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticated_request_for_nonexistent_user_is_rejected_without_500()
    {
        await using var factory = new AuthorizationGateTestFactory();
        using var client = factory.CreateClient();

        using var request = ProbeRequest(Guid.NewGuid());
        using var response = await client.SendAsync(request);

        // Principal autenticado, mas UserManager.GetUserAsync retorna null -> requisito
        // não satisfeito -> Forbidden. Nunca 500.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static HttpRequestMessage ProbeRequest(Guid userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, ProbePath);
        request.Headers.Add(TestAuthHandler.TestUserIdHeader, userId.ToString());
        return request;
    }

    private static async Task ConfirmEmailAsync(HttpClient client, AuthorizationGateTestFactory factory, Guid userId, string email)
    {
        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));
        var response = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Gate Teste",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);
    }
}
