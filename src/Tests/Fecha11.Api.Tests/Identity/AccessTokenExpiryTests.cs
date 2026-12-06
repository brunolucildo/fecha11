using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fábrica de teste com access token de vida curta (2 s), para provar o ciclo
/// real de expiração sem alterar código de produção: o override entra por
/// <c>PostConfigure&lt;JwtOptions&gt;</c> apenas no host de teste.
/// </summary>
public sealed class ShortLivedAccessTokenFactory : WebApplicationFactory<Program>
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromSeconds(2);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);

        builder.ConfigureServices(services =>
            services.PostConfigure<JwtOptions>(options => options.AccessTokenLifetime = AccessTokenLifetime));
    }
}

/// <summary>
/// R4 (spec 0003): access token que expira de verdade → <c>/me</c> dá 401 →
/// <c>/refresh</c> com o cookie devolve access token novo → <c>/me</c> volta a
/// dar 200. Cobre o ciclo de renovação que os testes de rotação de refresh
/// token não exercitam.
/// </summary>
public sealed class AccessTokenExpiryTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string MePath = "/api/v1/auth/me";
    private const string RefreshCookieName = "fecha11_refresh";

    [Fact]
    public async Task Expired_access_token_gets_401_and_refresh_issues_a_new_token_that_works()
    {
        await using var factory = new ShortLivedAccessTokenFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var email = UniqueEmail("expiry");

        try
        {
            // Registro e confirmação pelo fluxo de produção.
            var register = await client.PostAsJsonAsync(RegisterPath, new
            {
                fullName = "Expiracao Teste",
                email,
                password = ValidPassword,
                passwordConfirmation = ValidPassword,
            });
            Assert.Equal(HttpStatusCode.Created, register.StatusCode);
            using var registerBody = await register.Content.ReadFromJsonAsync<JsonDocument>();
            var userId = Guid.Parse(registerBody!.RootElement.GetProperty("id").GetString()!);

            await RunSendVerificationJobAsync(factory, userId);
            var (_, token) = ParseLink(GetLastLink(factory, email));
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(ConfirmPath, new { userId, token })).StatusCode);

            // Login: access token de vida curta + cookie de refresh.
            var login = await client.PostAsJsonAsync(LoginPath, new { email, password = ValidPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
            var accessToken = loginBody!.RootElement.GetProperty("accessToken").GetString()!;
            var refreshCookie = ExtractRefreshCookie(login)!;
            Assert.False(string.IsNullOrEmpty(refreshCookie));

            // Ainda válido logo após o login.
            Assert.Equal(HttpStatusCode.OK, await GetMeAsync(client, accessToken));

            // Espera a expiração real do access token.
            await Task.Delay(ShortLivedAccessTokenFactory.AccessTokenLifetime + TimeSpan.FromSeconds(1));

            Assert.Equal(HttpStatusCode.Unauthorized, await GetMeAsync(client, accessToken));

            // Renovação com o cookie: access token novo.
            using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, RefreshPath);
            refreshRequest.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookie}");
            var refresh = await client.SendAsync(refreshRequest);
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);

            using var refreshBody = await refresh.Content.ReadFromJsonAsync<JsonDocument>();
            var newAccessToken = refreshBody!.RootElement.GetProperty("accessToken").GetString()!;
            Assert.NotEqual(accessToken, newAccessToken);

            // O token novo funciona.
            Assert.Equal(HttpStatusCode.OK, await GetMeAsync(client, newAccessToken));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    private static async Task<HttpStatusCode> GetMeAsync(HttpClient client, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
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
}
