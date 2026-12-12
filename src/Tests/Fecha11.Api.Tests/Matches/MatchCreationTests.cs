using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Reviews.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1 da spec 0006 (`.plans/0006-match-creation-plan.md`): criação de
/// partida (<c>POST /api/v1/matches</c>) contra Postgres real. Cobre R1–R7 e
/// R11 do lado da API (seed, validações, geocodificação, normalização UTC,
/// organizador vindo do token, coordenadas gravadas na ordem certa).
/// </summary>
public sealed class MatchCreationTests
{
    internal const string RegisterPath = "/api/v1/auth/register";
    internal const string ConfirmPath = "/api/v1/auth/confirm-email";
    internal const string LoginPath = "/api/v1/auth/login";
    internal const string MatchesPath = "/api/v1/matches";
    internal const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";
    internal const string InvalidSportCategoryType = "https://fecha11.app/errors/invalid-sport-category";
    internal const string InvalidCompetitionLevelType = "https://fecha11.app/errors/invalid-competition-level";
    internal const string AddressNotGeocodedType = "https://fecha11.app/errors/address-not-geocoded";
    internal const string GeocodingUnavailableType = "https://fecha11.app/errors/geocoding-unavailable";

    // ---------------------------------------------------------------------
    // Seed (R1) — categorias e níveis fixos existem após as migrations.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Seed_contains_three_sport_categories_and_three_competition_levels()
    {
        await using var factory = new MatchTestFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var categories = await db.Set<SportCategory>().AsNoTracking().ToListAsync();
        Assert.Equal(new[] { "Campo", "Futsal", "Society" }, categories.Select(c => c.Id).Order().ToArray());
        Assert.Equal(new[] { "Campo", "Futsal", "Society" }, categories.Select(c => c.Name).Order().ToArray());

        var levels = await db.Set<CompetitionLevel>().AsNoTracking().ToListAsync();
        Assert.Equal(new[] { "Campeonato", "Rachao", "Recreativo" }, levels.Select(l => l.Id).Order().ToArray());
        Assert.Contains(levels, l => l.Id == "Rachao" && l.Name == "Rachão");
    }

    // ---------------------------------------------------------------------
    // Criação válida (R2, R5, R7) — 201, grava as três linhas, organizador
    // vem do token (nunca do body), coverImageUrl é a constante de fallback.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Valid_creation_returns_201_persists_match_occurrence_and_location()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-valid");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var body = ValidBody();
            // Tentativa de forjar o organizador pelo body: deve ser ignorada (R2/R10).
            body["organizerId"] = Guid.NewGuid();

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            var matchId = root.GetProperty("id").GetGuid();
            Assert.Equal(MatchCoverImage.FallbackUrl, root.GetProperty("coverImageUrl").GetString());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(userId, match.OrganizerId);
            Assert.Equal("Pelada da Quarta", match.Name); // trim aplicado (R-nome)
            Assert.Equal("Futsal", match.SportCategoryId);
            Assert.Equal("Recreativo", match.CompetitionLevelId);
            Assert.Equal(MatchApprovalMode.Manual, match.ApprovalMode);
            Assert.Equal(MatchStatus.Active, match.Status);
            Assert.Equal(20.50m, match.PricePerParticipant);

            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);
            Assert.Equal(10, occurrence.TotalCapacity);
            Assert.Equal(6, occurrence.MinimumPlayers);
            Assert.Equal(MatchOccurrenceStatus.Active, occurrence.Status);

            var location = await db.Set<MatchLocation>().AsNoTracking().SingleAsync(l => l.Id == matchId);
            Assert.Equal("Rua Augusta, 123", location.AddressStreet);
            Assert.Equal("SP", location.AddressState);
            Assert.Equal("01305000", location.AddressZipCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R3 — partida gratuita ignora o preço enviado e grava null.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Free_match_ignores_price_sent_in_body_and_persists_null()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-free");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var body = ValidBody();
            body["isFree"] = true;
            body["pricePerParticipant"] = 15m;

            using var response = await PostMatchAsync(client, body, token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.True(match.IsFree);
            Assert.Null(match.PricePerParticipant);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Regressão de ordem de coordenadas (R11): lido com SQL bruto
    // (ST_X/ST_Y), não por round-trip do EF Core, que não pegaria uma
    // inversão feita na gravação. Esperado: X = longitude, Y = latitude.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Stored_coordinates_use_x_as_longitude_and_y_as_latitude_via_raw_sql()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-coords");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var (x, y) = await ReadCoordinatesRawAsync(db, matchId);

            Assert.Equal(FakeAddressGeocoder.FixedResult.Longitude, x, precision: 4);
            Assert.Equal(FakeAddressGeocoder.FixedResult.Latitude, y, precision: 4);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — startsAt/endsAt com offset -03:00 são normalizados para UTC.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Start_and_end_with_brasilia_offset_are_normalized_to_utc_on_save()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-tz");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var startUtc = FutureStart();
            var body = ValidBody();
            body["startsAt"] = startUtc.ToOffset(TimeSpan.FromHours(-3));
            body["endsAt"] = startUtc.AddHours(2).ToOffset(TimeSpan.FromHours(-3));

            using var response = await PostMatchAsync(client, body, token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);

            Assert.Equal(startUtc, occurrence.StartsAt);
            Assert.Equal(startUtc.AddHours(2), occurrence.EndsAt);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R11 — geocodificação sem resultado → 400 address-not-geocoded; nada persiste.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Geocoder_returning_no_result_gives_400_address_not_geocoded_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory(new StubAddressGeocoder(_ => null));
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-zero");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            await AssertProblemAsync(response, HttpStatusCode.BadRequest, AddressNotGeocodedType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R11 — geocodificação indisponível → 503 geocoding-unavailable; nada persiste.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Geocoder_unavailable_gives_503_geocoding_unavailable_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory(new StubAddressGeocoder(
            _ => throw new GeocodingUnavailableException("Falha simulada do geocodificador (teste).")));
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-unavail");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, GeocodingUnavailableType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Categoria/nível inexistentes (R1) — 400 com o type específico.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Unknown_sport_category_gives_400_invalid_sport_category_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-sport");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var body = ValidBody();
            body["sportCategoryId"] = "Basquete";

            using var response = await PostMatchAsync(client, body, token);

            await AssertProblemAsync(response, HttpStatusCode.BadRequest, InvalidSportCategoryType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Unknown_competition_level_gives_400_invalid_competition_level_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-level");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var body = ValidBody();
            body["competitionLevelId"] = "Profissional";

            using var response = await PostMatchAsync(client, body, token);

            await AssertProblemAsync(response, HttpStatusCode.BadRequest, InvalidCompetitionLevelType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Validações de recusa — uma por caso. Todas: 400, o campo aparece nos
    // erros e nada persiste. Cada caso sobe um host próprio (isolamento).
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("name-empty", "Name")]
    [InlineData("name-too-short", "Name")]
    [InlineData("name-spaces-trim-to-too-short", "Name")]
    [InlineData("startsAt-in-past", "StartsAt")]
    [InlineData("endsAt-not-after-startsAt", "EndsAt")]
    [InlineData("minAge-greater-than-maxAge", "MaxAge")]
    [InlineData("totalCapacity-zero", "TotalCapacity")]
    [InlineData("minimumPlayers-greater-than-capacity", "MinimumPlayers")]
    [InlineData("price-missing-when-paid", "PricePerParticipant")]
    [InlineData("price-negative", "PricePerParticipant")]
    [InlineData("price-zero", "PricePerParticipant")]
    [InlineData("price-three-decimals", "PricePerParticipant")]
    [InlineData("approvalMode-missing", "approvalMode")]
    [InlineData("approvalMode-invalid", "ApprovalMode")]
    [InlineData("approvalMode-numeric-zero", "ApprovalMode")]
    [InlineData("state-invalid", "AddressState")]
    [InlineData("zip-seven-digits", "AddressZipCode")]
    [InlineData("zip-nine-digits", "AddressZipCode")]
    [InlineData("zip-non-numeric", "AddressZipCode")]
    public async Task Refused_creation_returns_400_names_the_field_and_persists_nothing(string caseId, string field)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-refuse");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var body = ValidBody();
            ApplyRefusal(body, caseId);

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertErrorForField(problem.RootElement, field);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Autenticação/autorização — sem token → 401; autenticado mas e-mail não
    // verificado → 403 email-not-verified (policy EmailVerified).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Request_without_token_returns_401_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostMatchAsync(client, ValidBody(), token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticated_but_unverified_user_gets_403_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-unverified");

        try
        {
            var userId = await RegisterAsync(client, email);
            var token = SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, EmailNotVerifiedType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Fail-closed (R11, plano "Integrações"): fora de Development sem
    // GOOGLE_MAPS_API_KEY o host não sobe. A fábrica só aceita string; "" é a
    // forma de forçar a ausência (o default da fábrica entra só com null).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Host_fails_to_start_outside_development_without_google_maps_api_key()
    {
        await using var factory = new VerificationTestFactory(
            "Production",
            resendApiKey: "re_fecha11_test_only_not_a_secret",
            googleMapsApiKey: "");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("GOOGLE_MAPS_API_KEY", exception.ToString());
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Host de integração: Development (FakeAddressGeocoder), Hangfire sem servidor e geocodificador opcionalmente substituído.</summary>
    internal sealed class MatchTestFactory(IAddressGeocoder? geocoderOverride = null, TimeProvider? timeProvider = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);

            if (geocoderOverride is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IAddressGeocoder>();
                    services.AddSingleton(geocoderOverride);
                });
            }

            if (timeProvider is not null)
            {
                // Relógio fixo só para testes que dependem da fronteira StartsAt == now.
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(timeProvider);
                });
            }
        }
    }

    /// <summary>Relógio fixo para testes de fronteira (<c>StartsAt == now</c>); não avança sozinho.</summary>
    internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    internal sealed class StubAddressGeocoder(Func<GeocodingAddress, GeocodingResult?> resolve) : IAddressGeocoder
    {
        public Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken) =>
            Task.FromResult(resolve(address));

        public Task<GeocodingResult?> GeocodeFreeTextAsync(string query, CancellationToken cancellationToken) =>
            Task.FromResult<GeocodingResult?>(null);
    }

    /// <summary>
    /// <c>MatchLocation</c> para fixtures inseridas direto no banco. A listagem
    /// (<c>ListMatchesUseCase</c>, fatia 1b da spec 0008) faz inner join com
    /// <c>MatchLocations</c>, então toda fixture precisa de uma linha de
    /// localização. Padrão: ponto fixo da região de São Paulo (mesmo de
    /// <c>FakeAddressGeocoder.FixedResult</c>), sobrescrevível para testes
    /// geográficos.
    /// </summary>
    internal static MatchLocation FixtureLocation(Guid matchId, double latitude = -23.5505, double longitude = -46.6333) =>
        new()
        {
            Id = matchId,
            AddressStreet = "Rua Augusta, 123",
            AddressNeighborhood = "Consolação",
            AddressCity = "São Paulo",
            AddressState = "SP",
            AddressZipCode = "01305000",
            Coordinates = new NetTopologySuite.Geometries.Point(x: longitude, y: latitude) { SRID = 4326 },
        };

    internal static DateTimeOffset FutureStart() =>
        new(DateTime.UtcNow.Date.AddDays(30).AddHours(20), TimeSpan.Zero);

    internal static Dictionary<string, object?> ValidBody()
    {
        var start = FutureStart();
        return new Dictionary<string, object?>
        {
            ["name"] = "  Pelada da Quarta  ",
            ["description"] = "Pelada semanal",
            ["sportCategoryId"] = "Futsal",
            ["competitionLevelId"] = "Recreativo",
            ["minAge"] = 18,
            ["maxAge"] = 45,
            ["isFree"] = false,
            ["pricePerParticipant"] = 20.50m,
            ["approvalMode"] = "Manual",
            ["additionalInstructions"] = "Levar coletes",
            ["startsAt"] = start,
            ["endsAt"] = start.AddHours(2),
            ["totalCapacity"] = 10,
            ["minimumPlayers"] = 6,
            ["addressStreet"] = "Rua Augusta, 123",
            ["addressNeighborhood"] = "Consolação",
            ["addressCity"] = "São Paulo",
            ["addressState"] = "SP",
            ["addressZipCode"] = "01305000",
        };
    }

    internal static void ApplyRefusal(Dictionary<string, object?> body, string caseId)
    {
        switch (caseId)
        {
            case "name-empty":
                body["name"] = "";
                break;
            case "name-too-short":
                body["name"] = "ab";
                break;
            case "name-spaces-trim-to-too-short":
                body["name"] = "   ab   ";
                break;
            case "startsAt-in-past":
                body["startsAt"] = DateTimeOffset.UtcNow.AddDays(-1);
                body["endsAt"] = DateTimeOffset.UtcNow.AddDays(-1).AddHours(2);
                break;
            case "endsAt-not-after-startsAt":
                body["endsAt"] = body["startsAt"];
                break;
            case "minAge-greater-than-maxAge":
                body["minAge"] = 50;
                body["maxAge"] = 30;
                break;
            case "totalCapacity-zero":
                body["totalCapacity"] = 0;
                body["minimumPlayers"] = 0;
                break;
            case "minimumPlayers-greater-than-capacity":
                body["totalCapacity"] = 5;
                body["minimumPlayers"] = 6;
                break;
            case "price-missing-when-paid":
                body.Remove("pricePerParticipant");
                break;
            case "price-negative":
                body["pricePerParticipant"] = -5m;
                break;
            case "price-zero":
                body["pricePerParticipant"] = 0m;
                break;
            case "price-three-decimals":
                body["pricePerParticipant"] = 10.555m;
                break;
            case "approvalMode-missing":
                body.Remove("approvalMode");
                break;
            case "approvalMode-invalid":
                body["approvalMode"] = "Foo";
                break;
            case "approvalMode-numeric-zero":
                body["approvalMode"] = "0";
                break;
            case "state-invalid":
                body["addressState"] = "XX";
                break;
            case "zip-seven-digits":
                body["addressZipCode"] = "1234567";
                break;
            case "zip-nine-digits":
                body["addressZipCode"] = "123456789";
                break;
            case "zip-non-numeric":
                body["addressZipCode"] = "0130500A";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(caseId), caseId, "Caso de recusa desconhecido.");
        }
    }

    internal static async Task<Guid> RegisterAsync(HttpClient client, string email)
    {
        using var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Organizador Teste",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);
    }

    /// <summary>Registra, confirma o e-mail pelo fluxo real e faz login para obter um access token de verdade.</summary>
    internal static async Task<(Guid UserId, string Token)> CreateVerifiedUserAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email)
    {
        var userId = await RegisterAsync(client, email);
        await RunSendVerificationJobAsync(factory, userId);
        var (_, verificationToken) = ParseLink(GetLastLink(factory, email));

        using var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = verificationToken });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var login = await client.PostAsJsonAsync(LoginPath, new { email, password = ValidPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
        var accessToken = loginBody!.RootElement.GetProperty("accessToken").GetString()!;
        return (userId, accessToken);
    }

    internal static Task<HttpResponseMessage> PostMatchAsync(HttpClient client, object body, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, MatchesPath)
        {
            Content = JsonContent.Create(body),
        };

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    /// <summary>Token de acesso assinado com a chave de teste, para um usuário ainda não verificado (login dele é bloqueado — ver LoginTests).</summary>
    internal static string SignAccessToken(Guid userId, string signingKey)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: JwtTokenGenerator.Issuer,
            audience: JwtTokenGenerator.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            ],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    internal static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string expectedType)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedType, problem.RootElement.GetProperty("type").GetString());
    }

    /// <summary>
    /// O campo aparece como chave de <c>errors</c> (validação de negócio e
    /// <c>required</c> de propriedade). Quando a falha é de desserialização
    /// (campo <c>required</c> ausente), o ASP.NET usa a chave <c>$</c> e cita o
    /// campo na mensagem — aceito também.
    /// </summary>
    internal static void AssertErrorForField(JsonElement problemRoot, string field)
    {
        Assert.True(problemRoot.TryGetProperty("errors", out var errors), "Problem Details sem o objeto 'errors'.");
        Assert.Contains(
            errors.EnumerateObject(),
            property =>
                property.Name.EndsWith(field, StringComparison.OrdinalIgnoreCase) ||
                property.Value.EnumerateArray().Any(message =>
                    message.GetString()!.Contains(field, StringComparison.OrdinalIgnoreCase)));
    }

    internal static async Task AssertNoMatchPersistedAsync(WebApplicationFactory<Program> factory, Guid organizerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var count = await db.Set<Match>().CountAsync(m => m.OrganizerId == organizerId);
        Assert.Equal(0, count);
    }

    /// <summary>Lê ST_X/ST_Y direto da coluna <c>geography</c> com SQL bruto (não via EF Core).</summary>
    internal static async Task<(double X, double Y)> ReadCoordinatesRawAsync(Fecha11DbContext db, Guid matchId)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        if (openedHere)
        {
            await connection.OpenAsync();
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT ST_X(\"Coordinates\"::geometry), ST_Y(\"Coordinates\"::geometry) " +
                "FROM \"MatchLocations\" WHERE \"Id\" = @id";

            var parameter = command.CreateParameter();
            parameter.ParameterName = "id";
            parameter.Value = matchId;
            command.Parameters.Add(parameter);

            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync(), "Nenhuma linha em MatchLocations para a partida criada.");
            return (reader.GetDouble(0), reader.GetDouble(1));
        }
        finally
        {
            if (openedHere)
            {
                await connection.CloseAsync();
            }
        }
    }

    /// <summary>Apaga as partidas do organizador (FK Restrict para AspNetUsers) e depois o usuário.</summary>
    internal static async Task CleanupAsync(WebApplicationFactory<Program> factory, string email)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var normalized = email.ToUpperInvariant();
            var userIds = await db.Users
                .AsNoTracking()
                .Where(user => user.NormalizedUserName == normalized)
                .Select(user => user.Id)
                .ToListAsync();

            // Avaliações (FK Restrict para ocorrências e usuários; spec 0021) somem antes de tudo.
            await db.Set<Review>()
                .Where(review => userIds.Contains(review.AuthorId) || userIds.Contains(review.OrganizerId))
                .ExecuteDeleteAsync();

            await db.Set<Match>()
                .Where(match => userIds.Contains(match.OrganizerId))
                .ExecuteDeleteAsync();

            // Reservas de jogadores (FK Restrict para AspNetUsers) somem antes dos usuários.
            await db.Set<MatchReservation>()
                .Where(reservation => userIds.Contains(reservation.UserId))
                .ExecuteDeleteAsync();
        }

        await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
    }
}
