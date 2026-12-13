using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0031 (explorar sem conta), back-end, fatia 1: <c>POST /api/v1/matches/search-location</c>
/// para visitante anônimo (R1, R4, R5 via <c>LocationSearch</c>). O geocodificador
/// do ambiente de teste é o <c>FakeAddressGeocoder</c> (Development), que devolve
/// coordenada fixa para qualquer texto.
/// </summary>
public sealed class SearchLocationAnonymousTests
{
    private const string SearchPath = MatchesPath + "/search-location";
    private const string ProblemUnauthenticated = "https://fecha11.app/errors/unauthenticated";
    private const string ProblemTooManyRequests = "https://fecha11.app/errors/too-many-requests";
    private const string ProblemEmailNotVerified = "https://fecha11.app/errors/email-not-verified";

    [Fact]
    public async Task Anonymous_search_location_returns_200_with_coordinates()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostSearchAsync(client, authorization: null, new { address = "Av. Paulista, 1578" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Number, json.RootElement.GetProperty("latitude").ValueKind);
        Assert.Equal(JsonValueKind.Number, json.RootElement.GetProperty("longitude").ValueKind);
    }

    [Fact]
    public async Task Anonymous_search_location_with_short_address_returns_400()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostSearchAsync(client, authorization: null, new { address = "ab" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Expired_token_on_search_location_returns_401_problem_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        var expired = SignToken(Guid.NewGuid(), DefaultTestJwtSigningKey, DateTime.UtcNow.AddMinutes(-5));
        using var response = await PostSearchAsync(client, "Bearer " + expired, new { address = "Av. Paulista, 1578" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(ProblemUnauthenticated, json.RootElement.GetProperty("type").GetString());
        Assert.False(json.RootElement.TryGetProperty("latitude", out _));
    }

    [Fact]
    public async Task Malformed_token_on_search_location_returns_401_problem_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostSearchAsync(client, "Bearer nao-e-um-jwt", new { address = "Av. Paulista, 1578" });

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ProblemUnauthenticated);
        Assert.True(response.Headers.WwwAuthenticate.Any(), "WWW-Authenticate deve estar presente no 401.");
    }

    [Fact]
    public async Task Non_bearer_authorization_on_search_location_returns_401_problem_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostSearchAsync(client, "Basic dXN1YXJpbzpzZW5oYQ==", new { address = "Av. Paulista, 1578" });

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ProblemUnauthenticated);
        Assert.True(response.Headers.WwwAuthenticate.Any(), "WWW-Authenticate deve estar presente no 401.");
    }

    [Fact]
    public async Task Valid_token_for_unverified_account_on_search_location_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-search-unverified");

        try
        {
            var userId = await RegisterAsync(client, email);
            var token = SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var response = await PostSearchAsync(client, "Bearer " + token, new { address = "Av. Paulista, 1578" });

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, ProblemEmailNotVerified);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Third_anonymous_search_from_same_ip_returns_429()
    {
        await using var factory = new SearchLocationLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var ok = await PostSearchAsync(client, authorization: null, new { address = "Av. Paulista, 1578" });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await PostSearchAsync(client, authorization: null, new { address = "Av. Paulista, 1578" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var json = JsonDocument.Parse(await limited.Content.ReadAsStringAsync());
        Assert.Equal(ProblemTooManyRequests, json.RootElement.GetProperty("type").GetString());
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static async Task<HttpResponseMessage> PostSearchAsync(HttpClient client, string? authorization, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, SearchPath)
        {
            Content = JsonContent.Create(body),
        };

        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        return await client.SendAsync(request);
    }

    private static string SignToken(Guid userId, string signingKey, DateTime expiresUtc)
    {
        var token = new JwtSecurityToken(
            issuer: JwtTokenGenerator.Issuer,
            audience: JwtTokenGenerator.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            ],
            notBefore: expiresUtc.AddMinutes(-10),
            expires: expiresUtc,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Host com o limite do <c>LocationSearch</c> baixo (2); geocodificador padrão de Development.</summary>
    private sealed class SearchLocationLimitFactory(int permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:LocationSearch:PermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));
        }
    }
}
