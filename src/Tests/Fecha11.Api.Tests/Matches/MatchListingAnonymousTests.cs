using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0031 (explorar sem conta), back-end, fatia 1: <c>GET /api/v1/matches</c>
/// para visitante anônimo contra Postgres real. Cobre R1–R6 e R15 (API).
///
/// - Anônimo (sem cabeçalho <c>Authorization</c>): 200 com a projeção pública
///   (16 chaves por item, sem <c>latitude</c>/<c>longitude</c>).
/// - Token presente e não autenticado (expirado, malformado, não-Bearer): 401
///   Problem Details, nunca a projeção anônima.
/// - Autenticado sem e-mail verificado: 403 <c>email-not-verified</c>.
/// - Autenticado e verificado: contrato de hoje, com coordenadas.
/// - Rate limit <c>PublicMatchList</c> (R5): só anônimos contam, por IP.
///
/// Fixtures são inseridas direto no banco (ver <see cref="MatchListingTests"/>),
/// e cada teste limpa as suas.
/// </summary>
public sealed class MatchListingAnonymousTests
{
    private static readonly DateTimeOffset Anchor = new(DateTime.UtcNow.Date.AddDays(45), TimeSpan.Zero);

    private static readonly string[] ExpectedPublicItemFields =
    [
        "matchId", "occurrenceId", "name", "sportCategoryId", "competitionLevelId",
        "startsAt", "endsAt", "isFree", "pricePerParticipant", "totalCapacity",
        "availableSlots", "coverImageUrl", "distanceKm", "organizerRating",
        "fromMyGroups", "isFeatured",
    ];

    private static readonly string[] ForbiddenPublicItemFields =
    [
        "latitude", "longitude", "organizerId", "address", "description",
    ];

    private const string ProblemUnauthenticated = "https://fecha11.app/errors/unauthenticated";
    private const string ProblemEmailNotVerified = "https://fecha11.app/errors/email-not-verified";
    private const string ProblemTooManyRequests = "https://fecha11.app/errors/too-many-requests";

    // ---------------------------------------------------------------------
    // (a) R1/R2 — sem token: 200 com a forma de página.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_list_returns_200_with_paging_envelope()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-env");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", authorization: null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal(JsonValueKind.Array, root.GetProperty("items").ValueKind);
            Assert.Equal(1, root.GetProperty("page").GetInt32());
            Assert.Equal(50, root.GetProperty("pageSize").GetInt32());
            Assert.True(root.GetProperty("totalCount").GetInt32() >= 1);
            _ = root.GetProperty("hasNextPage").GetBoolean();
            Assert.Contains(root.GetProperty("items").EnumerateArray(), item => item.GetProperty("occurrenceId").GetGuid() == occurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (b) R2 — JSON bruto de um item: exatamente 16 chaves, nenhuma coordenada
    // nem campo interno.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_item_raw_json_has_exactly_the_16_public_keys_and_no_coordinates()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-keys");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", authorization: null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var item = FindItem(await response.Content.ReadAsStringAsync(), occurrenceId);
            var keys = item.EnumerateObject().Select(property => property.Name).ToList();

            Assert.Equal(16, keys.Count);
            Assert.Equal(
                ExpectedPublicItemFields.OrderBy(name => name, StringComparer.Ordinal),
                keys.OrderBy(name => name, StringComparer.Ordinal));

            foreach (var forbidden in ForbiddenPublicItemFields)
            {
                Assert.DoesNotContain(forbidden, keys);
            }

            Assert.Equal(JsonValueKind.False, item.GetProperty("fromMyGroups").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (c) R15 — fromMyGroups é ignorado para anônimo: o mesmo corpo com e sem o
    // parâmetro, e fromMyGroups sempre false.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_fromMyGroups_true_returns_same_list_as_without_parameter()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-fmg");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            using var plain = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", authorization: null);
            using var flagged = await GetAsync(client, MatchesPath + "?page=1&pageSize=50&fromMyGroups=true", authorization: null);

            Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
            Assert.Equal(HttpStatusCode.OK, flagged.StatusCode);

            using var plainJson = JsonDocument.Parse(await plain.Content.ReadAsStringAsync());
            using var flaggedJson = JsonDocument.Parse(await flagged.Content.ReadAsStringAsync());

            Assert.Equal(
                plainJson.RootElement.GetProperty("items").GetRawText(),
                flaggedJson.RootElement.GetProperty("items").GetRawText());
            Assert.Equal(
                plainJson.RootElement.GetProperty("totalCount").GetInt32(),
                flaggedJson.RootElement.GetProperty("totalCount").GetInt32());

            foreach (var item in flaggedJson.RootElement.GetProperty("items").EnumerateArray())
            {
                Assert.Equal(JsonValueKind.False, item.GetProperty("fromMyGroups").ValueKind);
            }

            Assert.Contains(
                flaggedJson.RootElement.GetProperty("items").EnumerateArray(),
                item => item.GetProperty("occurrenceId").GetGuid() == occurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (d) Logado e verificado: contrato de hoje, com latitude/longitude.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Authenticated_verified_list_keeps_coordinates_in_the_item()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("auth-list-coords");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", "Bearer " + token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var item = FindItem(await response.Content.ReadAsStringAsync(), occurrenceId);
            // Logado: exatamente as 16 chaves públicas + latitude/longitude (18).
            var keys = item.EnumerateObject().Select(property => property.Name).ToList();
            Assert.Equal(18, keys.Count);
            Assert.Equal(
                ExpectedPublicItemFields.Concat(["latitude", "longitude"]).OrderBy(name => name, StringComparer.Ordinal),
                keys.OrderBy(name => name, StringComparer.Ordinal));

            Assert.Equal(JsonValueKind.Number, item.GetProperty("latitude").ValueKind);
            Assert.Equal(JsonValueKind.Number, item.GetProperty("longitude").ValueKind);
            Assert.Equal(-23.55, item.GetProperty("latitude").GetDouble(), 1);
            Assert.Equal(-46.63, item.GetProperty("longitude").GetDouble(), 1);
            Assert.Equal(JsonValueKind.False, item.GetProperty("fromMyGroups").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (e) R4 — token presente e inválido nunca cai na projeção anônima.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Expired_token_returns_401_problem_details_not_the_public_projection()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-expired");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            await InsertFixtureAsync(factory, userId, Anchor);

            var expired = SignToken(userId, DefaultTestJwtSigningKey, DateTime.UtcNow.AddMinutes(-5));
            using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", "Bearer " + expired);

            await AssertUnauthenticatedAsync(response);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Malformed_token_returns_401_problem_details_not_the_public_projection()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", "Bearer nao-e-um-jwt");

        await AssertUnauthenticatedAsync(response);
    }

    [Fact]
    public async Task Non_bearer_authorization_header_returns_401_problem_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", "Basic dXN1YXJpbzpzZW5oYQ==");

        await AssertUnauthenticatedAsync(response);
    }

    // ---------------------------------------------------------------------
    // R6 — o Append de Vary não apaga os cabeçalhos CORS de Development. Com
    // origem fixa (WithOrigins) o ASP.NET não emite "Vary: Origin" (a ACAO é
    // estática), então o que se afirma é: ACAO da origem do front presente e
    // Vary com Authorization na mesma resposta.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cors_allow_origin_coexists_with_vary_authorization_in_development()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        var request = new HttpRequestMessage(HttpMethod.Get, MatchesPath + "?page=1&pageSize=5");
        request.Headers.TryAddWithoutValidation("Origin", "http://localhost:3000");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Authorization", response.Headers.Vary, StringComparer.OrdinalIgnoreCase);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOrigin), "CORS deveria responder Access-Control-Allow-Origin para o front de Development.");
        Assert.Equal("http://localhost:3000", allowOrigin.Single());
    }

    // ---------------------------------------------------------------------
    // (f) R4 — token válido de conta não verificada: 403 email-not-verified.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Valid_token_for_unverified_account_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-unverified");

        try
        {
            var userId = await RegisterAsync(client, email);
            var token = SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=50", "Bearer " + token);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, ProblemEmailNotVerified);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(json.RootElement.TryGetProperty("items", out _));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (g) R6 — Cache-Control: no-store e Vary contendo Authorization, nos dois casos.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cache_headers_are_no_store_and_vary_authorization_for_anonymous_and_authenticated()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-headers");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var anonymous = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null);
            using var authenticated = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", "Bearer " + token);

            foreach (var response in new[] { anonymous, authenticated })
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty);
                Assert.Contains("Authorization", response.Headers.Vary, StringComparer.OrdinalIgnoreCase);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (h) R10 — busca por localização anônima: distanceKm presente e sem coordenadas.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_location_search_returns_distance_without_coordinates()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("anon-list-geo");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            using var response = await GetAsync(
                client,
                MatchesPath + "?page=1&pageSize=50&lat=-23.5505&lng=-46.6333&radiusKm=10&sortBy=distance",
                authorization: null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var item = FindItem(await response.Content.ReadAsStringAsync(), occurrenceId);
            Assert.Equal(JsonValueKind.Number, item.GetProperty("distanceKm").ValueKind);
            Assert.False(item.TryGetProperty("latitude", out _));
            Assert.False(item.TryGetProperty("longitude", out _));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R5 — rate limit por IP só para anônimos (limite 2 via configuração).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Third_anonymous_request_from_same_ip_returns_429()
    {
        await using var factory = new PublicListLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var ok = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(ProblemTooManyRequests, await ReadProblemTypeAsync(limited));
    }

    [Fact]
    public async Task Different_ips_via_x_forwarded_for_do_not_share_the_anonymous_quota()
    {
        await using var factory = new PublicListLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var ok = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null, forwardedFor: "198.51.100.10");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limitedA = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null, forwardedFor: "198.51.100.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedA.StatusCode);

        using var otherIp = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null, forwardedFor: "198.51.100.11");
        Assert.Equal(HttpStatusCode.OK, otherIp.StatusCode);
    }

    [Fact]
    public async Task Invalid_token_consumes_the_anonymous_quota_of_its_ip()
    {
        await using var factory = new PublicListLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var rejected = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", "Bearer nao-e-um-jwt");
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }

        using var limited = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", authorization: null);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Authenticated_user_is_not_limited_by_the_anonymous_policy()
    {
        await using var factory = new PublicListLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();
        var email = UniqueEmail("auth-list-nolimit");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            for (var attempt = 1; attempt <= 5; attempt++)
            {
                using var response = await GetAsync(client, MatchesPath + "?page=1&pageSize=5", "Bearer " + token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>
    /// Envia um GET. <paramref name="authorization"/> é o valor bruto do cabeçalho
    /// (<c>null</c> = sem cabeçalho, ou seja, anônimo). Usa <c>TryAddWithoutValidation</c>
    /// para aceitar esquemas que não são Bearer.
    /// </summary>
    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string url,
        string? authorization,
        string? forwardedFor = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        if (forwardedFor is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        }

        return await client.SendAsync(request);
    }

    private static JsonElement FindItem(string body, Guid occurrenceId)
    {
        using var json = JsonDocument.Parse(body);
        var match = json.RootElement.GetProperty("items").EnumerateArray()
            .FirstOrDefault(item => item.GetProperty("occurrenceId").GetGuid() == occurrenceId);
        Assert.NotEqual(JsonValueKind.Undefined, match.ValueKind);

        // O JsonDocument é descartado aqui; clonar o elemento preserva o conteúdo.
        return match.Clone();
    }

    /// <summary>
    /// Cópia do <c>InsertFixtureAsync</c> de <see cref="MatchListingTests"/> (privado
    /// lá): insere partida, localização e ocorrência direto no banco, contornando
    /// a validação de data futura do <c>POST</c>.
    /// </summary>
    private static async Task<(Guid MatchId, Guid OccurrenceId)> InsertFixtureAsync(
        WebApplicationFactory<Program> factory,
        Guid organizerId,
        DateTimeOffset startsAt)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida anônima",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            PricePerParticipant = null,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 10,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();
        return (match.Id, occurrence.Id);
    }

    private static async Task AssertUnauthenticatedAsync(HttpResponseMessage response)
    {
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, ProblemUnauthenticated);
        Assert.True(response.Headers.WwwAuthenticate.Any(), "WWW-Authenticate deve estar presente no 401.");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(json.RootElement.TryGetProperty("items", out _), "401 não pode trazer a projeção anônima.");
    }

    private static async Task<string?> ReadProblemTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    /// <summary>
    /// Token JWT assinado com a chave de teste e expiração dada (o <c>ClockSkew</c>
    /// do host é zero, então um token expirado minutos atrás já é recusado).
    /// </summary>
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

    /// <summary>
    /// Host de integração com o limite de <c>PublicMatchList</c> baixo (2), para provar o 429.
    /// <c>UseSetting</c> tem precedência sobre o <c>appsettings.Development.json</c> (1000).
    /// </summary>
    private sealed class PublicListLimitFactory(int permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:PublicMatchList:PermitLimit", permitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
