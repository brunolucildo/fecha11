using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0038, fatia 2: <c>GET /api/v1/matches/share/{code}?occurrenceId=</c> (rota pública do
/// link curto) contra Postgres real. Cobre R3 (projeção exata, JSON bruto), R4 (seleção de data,
/// <c>occurrenceStatus</c>/<c>nextOccurrenceId</c>), R5 (<c>404</c> uniforme), R13 (token inválido
/// responde anônimo; rate limit <c>PublicShare</c> por IP) e a imagem de capa sem foto do Google.
///
/// Cada teste busca pelo <c>ShareCode</c> da própria partida (não depende da primeira página da
/// listagem) e remove suas fixtures ao fim.
/// </summary>
public sealed class MatchSharePublicTests
{
    private const string SharePath = "/api/v1/matches/share/";
    private const string ProblemNotFound = "https://fecha11.app/errors/match-not-found";
    private const string ProblemTooManyRequests = "https://fecha11.app/errors/too-many-requests";
    private const string FallbackCoverUrl = "/brand/match-cover-fallback.svg";
    private const string Street = "Rua Segredo Teste, 987";
    private const string Zip = "04567891";
    private const string Neighborhood = "Bairro Teste Share";
    private const string City = "Cidade Teste";
    private const string State = "SP";
    private const string Description = "Descricao secreta do teste de link";
    private const string NonexistentCode = "zzzzzz22";

    private static readonly string[] PublicKeys =
    [
        "matchId", "occurrenceId", "name", "sportCategoryId", "competitionLevelId",
        "startsAt", "endsAt", "isFree", "pricePerParticipant", "totalCapacity",
        "availableSlots", "coverImageUrl", "organizerRating", "neighborhood", "city", "state",
        "occurrenceStatus", "nextOccurrenceId",
    ];

    private static readonly string[] ForbiddenKeys =
    [
        "description", "organizerId", "organizerName", "externalConfirmedCount", "prefilledSlots",
        "confirmedCount", "shareCode", "participants", "confirmedParticipants", "latitude", "longitude",
    ];

    // ---------------------------------------------------------------------
    // 1. R3 — sem token: 200 com exatamente as 18 chaves; nada sensível no JSON bruto.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_response_has_exactly_the_18_public_keys_and_no_sensitive_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-keys");
        var participantEmail = UniqueEmail("share-keys-p");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (participantId, _) = await CreateVerifiedUserAsync(factory, client, participantEmail);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId, description: Description);
            var occurrenceId = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10), confirmed: 1, external: 3);
            await InsertConfirmedReservationAsync(factory, occurrenceId, participantId);

            using var response = await GetShareAsync(client, code);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);
            var names = json.RootElement.EnumerateObject().Select(p => p.Name).ToList();

            Assert.Equal(18, names.Count);
            Assert.Equal(
                PublicKeys.OrderBy(n => n, StringComparer.Ordinal),
                names.OrderBy(n => n, StringComparer.Ordinal));

            foreach (var forbidden in ForbiddenKeys)
            {
                Assert.DoesNotContain(forbidden, names, StringComparer.OrdinalIgnoreCase);
            }

            Assert.DoesNotContain(names, n => n.StartsWith("address", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(Street, body);
            Assert.DoesNotContain(Zip, body);
            Assert.DoesNotContain(Description, body);
            Assert.DoesNotContain(email, body);
            Assert.DoesNotContain(participantEmail, body);
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, participantEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 2. R3/R4 — valores: bairro/cidade/UF, vagas, status, próxima nula, preço nulo se grátis.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Values_are_correct_for_a_free_single_future_match()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-values");
        var participantEmail = UniqueEmail("share-values-p");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (participantId, _) = await CreateVerifiedUserAsync(factory, client, participantEmail);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId, isFree: true);
            var occurrenceId = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10), total: 10, confirmed: 1, external: 3);
            await InsertConfirmedReservationAsync(factory, occurrenceId, participantId);

            using var response = await GetShareAsync(client, code);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var root = (await JsonAsync(response)).RootElement;

            Assert.Equal(matchId, root.GetProperty("matchId").GetGuid());
            Assert.Equal(occurrenceId, root.GetProperty("occurrenceId").GetGuid());
            Assert.Equal(Neighborhood, root.GetProperty("neighborhood").GetString());
            Assert.Equal(City, root.GetProperty("city").GetString());
            Assert.Equal(State, root.GetProperty("state").GetString());
            Assert.Equal(10, root.GetProperty("totalCapacity").GetInt32());
            Assert.Equal(6, root.GetProperty("availableSlots").GetInt32()); // 10 - 1 confirmado - 3 externas
            Assert.Equal("Active", root.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("nextOccurrenceId").ValueKind);
            Assert.True(root.GetProperty("isFree").GetBoolean());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("pricePerParticipant").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, participantEmail);
        }
    }

    [Fact]
    public async Task Paid_match_returns_price_per_participant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-paid");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (_, code) = await InsertMatchAsync(factory, organizerId, isFree: false, price: 25.5m);
            await InsertOccurrenceAsync(factory, await MatchIdByCodeAsync(factory, code), DaysFromNow(10));

            using var response = await GetShareAsync(client, code);
            var root = (await JsonAsync(response)).RootElement;

            Assert.False(root.GetProperty("isFree").GetBoolean());
            Assert.Equal(25.5m, root.GetProperty("pricePerParticipant").GetDecimal());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 3. R4 — seleção de data numa série de 3 datas futuras.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Series_without_occurrence_id_picks_nearest_and_explicit_id_picks_that_date()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-series");
        var otherEmail = UniqueEmail("share-series-o");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (otherOrganizerId, _) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            var first = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));
            var second = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(20));
            var third = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(30));
            var (_, otherCode) = await InsertMatchAsync(factory, otherOrganizerId);
            var otherMatchOccurrence = await InsertOccurrenceAsync(factory, await MatchIdByCodeAsync(factory, otherCode), DaysFromNow(15));

            using (var nearest = await GetShareAsync(client, code))
            {
                Assert.Equal(HttpStatusCode.OK, nearest.StatusCode);
                Assert.Equal(first, (await JsonAsync(nearest)).RootElement.GetProperty("occurrenceId").GetGuid());
            }

            using (var explicitSecond = await GetShareAsync(client, code, second.ToString()))
            {
                Assert.Equal(HttpStatusCode.OK, explicitSecond.StatusCode);
                Assert.Equal(second, (await JsonAsync(explicitSecond)).RootElement.GetProperty("occurrenceId").GetGuid());
            }

            using (var ofOtherMatch = await GetShareAsync(client, code, otherMatchOccurrence.ToString()))
            {
                Assert.Equal(HttpStatusCode.NotFound, ofOtherMatch.StatusCode);
            }

            using (var notGuid = await GetShareAsync(client, code, "abc"))
            {
                Assert.Equal(HttpStatusCode.NotFound, notGuid.StatusCode);
            }

            Assert.NotEqual(Guid.Empty, third);
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, otherEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 4. R4 — data cancelada e data encerrada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cancelled_occurrence_returns_200_cancelled_with_next_active_future()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-cancel");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            var cancelled = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10), status: MatchOccurrenceStatus.Cancelled);
            var next = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(20));

            using var response = await GetShareAsync(client, code, cancelled.ToString());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var root = (await JsonAsync(response)).RootElement;
            Assert.Equal("Cancelled", root.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(next, root.GetProperty("nextOccurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelled_occurrence_without_next_returns_200_with_null_next()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-cancel-solo");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            var cancelled = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10), status: MatchOccurrenceStatus.Cancelled);

            using var response = await GetShareAsync(client, code, cancelled.ToString());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var root = (await JsonAsync(response)).RootElement;
            Assert.Equal("Cancelled", root.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("nextOccurrenceId").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Ended_active_occurrence_returns_200_active_with_next_active_future()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-ended");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            var ended = await InsertOccurrenceAsync(
                factory, matchId, DateTimeOffset.UtcNow.AddHours(-3), endsAt: DateTimeOffset.UtcNow.AddHours(-1));
            var next = await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));

            using var response = await GetShareAsync(client, code, ended.ToString());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var root = (await JsonAsync(response)).RootElement;
            Assert.Equal("Active", root.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(next, root.GetProperty("nextOccurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Ended_active_occurrence_without_next_returns_200_with_null_next()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-ended-solo");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            var ended = await InsertOccurrenceAsync(
                factory, matchId, DateTimeOffset.UtcNow.AddHours(-3), endsAt: DateTimeOffset.UtcNow.AddHours(-1));

            using var response = await GetShareAsync(client, code, ended.ToString());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var root = (await JsonAsync(response)).RootElement;
            Assert.Equal("Active", root.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("nextOccurrenceId").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 5. R5 — 404 uniforme: corpo idêntico para todos os casos de indisponibilidade.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Unavailable_cases_return_identical_404_problem_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-404");
        var otherEmail = UniqueEmail("share-404-o");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (otherOrganizerId, _) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));
            var (cancelledId, cancelledCode) = await InsertMatchAsync(factory, organizerId, status: MatchStatus.Cancelled);
            await InsertOccurrenceAsync(factory, cancelledId, DaysFromNow(10));
            var (_, otherCode) = await InsertMatchAsync(factory, otherOrganizerId);
            var otherOccurrence = await InsertOccurrenceAsync(factory, await MatchIdByCodeAsync(factory, otherCode), DaysFromNow(12));

            using var reference = await GetShareAsync(client, NonexistentCode);
            Assert.Equal(HttpStatusCode.NotFound, reference.StatusCode);
            var referenceBody = await NormalizedProblemAsync(reference);
            Assert.Contains(ProblemNotFound, referenceBody);

            var cases = new (string Label, string Code, string? OccurrenceId)[]
            {
                ("código de 3 símbolos", "abc", null),
                ("código de 9 símbolos", "abcdefgh2", null),
                ("maiúsculas com 0 proibido", "AbCdEf0h", null),
                ("símbolo proibido", "abcdef-h", null),
                ("partida cancelada", cancelledCode, null),
                ("occurrenceId não-GUID", code, "abc"),
                ("occurrenceId de outra partida", code, otherOccurrence.ToString()),
            };

            foreach (var (label, caseCode, occurrenceId) in cases)
            {
                using var response = await GetShareAsync(client, caseCode, occurrenceId);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{label}: status {(int)response.StatusCode}");
                Assert.Equal(referenceBody, await NormalizedProblemAsync(response));
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Uppercase_code_of_existing_match_is_normalized_and_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-upper");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));

            using var response = await GetShareAsync(client, code.ToUpperInvariant());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(matchId, (await JsonAsync(response)).RootElement.GetProperty("matchId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 6. R13 — token inválido é ignorado: responde anônimo, não 401.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Invalid_bearer_token_is_ignored_and_the_route_answers_anonymously()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-token");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(factory, organizerId);
            await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));

            using var response = await GetShareAsync(client, code, authorization: "Bearer lixo");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(matchId, (await JsonAsync(response)).RootElement.GetProperty("matchId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 7. R13 — rate limit PublicShare por IP: 4ª chamada com limite 3 → 429.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Fourth_call_over_the_public_share_limit_returns_429_problem_details()
    {
        await using var factory = new PublicSharePermitFactory("3");
        using var client = factory.CreateClient();

        for (var i = 1; i <= 3; i++)
        {
            using var allowed = await GetShareAsync(client, NonexistentCode);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.StatusCode);
        }

        using var limited = await GetShareAsync(client, NonexistentCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var json = await JsonAsync(limited);
        Assert.Equal(ProblemTooManyRequests, json.RootElement.GetProperty("type").GetString());
    }

    // ---------------------------------------------------------------------
    // 8. Capa nunca é a foto do Google: GooglePlace → URL de fallback da marca.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Google_place_cover_is_replaced_by_brand_fallback()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-cover");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await InsertMatchAsync(
                factory, organizerId, cover: MatchCoverImageSource.GooglePlace, coverKey: "https://lh3.googleusercontent.com/places-foto-teste");
            await InsertOccurrenceAsync(factory, matchId, DaysFromNow(10));

            using var response = await GetShareAsync(client, code);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            var coverUrl = (await JsonAsync(response)).RootElement.GetProperty("coverImageUrl").GetString();
            Assert.Equal(FallbackCoverUrl, coverUrl);
            Assert.DoesNotContain("googleusercontent", body, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Fixtures e utilitários (inseridos direto no banco; cada teste limpa os seus).
    // ---------------------------------------------------------------------

    private static DateTimeOffset DaysFromNow(int days) =>
        new(DateTime.UtcNow.Date.AddDays(days).AddHours(20), TimeSpan.Zero);

    private static async Task<(Guid MatchId, string ShareCode)> InsertMatchAsync(
        MatchTestFactory factory,
        Guid organizerId,
        MatchStatus status = MatchStatus.Active,
        bool isFree = true,
        decimal? price = null,
        string? description = null,
        MatchCoverImageSource cover = MatchCoverImageSource.None,
        string? coverKey = null)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Pelada do link compartilhado",
            Description = description,
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = isFree,
            PricePerParticipant = price,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = status,
            CoverImageSource = cover,
            CoverImageKey = coverKey,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(new MatchLocation
        {
            Id = match.Id,
            AddressStreet = Street,
            AddressNeighborhood = Neighborhood,
            AddressCity = City,
            AddressState = State,
            AddressZipCode = Zip,
            Coordinates = new Point(x: -46.6333, y: -23.5505) { SRID = 4326 },
        });
        await db.SaveChangesAsync();

        return (match.Id, match.ShareCode);
    }

    private static async Task<Guid> InsertOccurrenceAsync(
        MatchTestFactory factory,
        Guid matchId,
        DateTimeOffset startsAt,
        DateTimeOffset? endsAt = null,
        MatchOccurrenceStatus status = MatchOccurrenceStatus.Active,
        int total = 10,
        int confirmed = 0,
        int external = 0)
    {
        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = matchId,
            StartsAt = startsAt,
            EndsAt = endsAt ?? startsAt.AddHours(2),
            TotalCapacity = total,
            MinimumPlayers = 1,
            ConfirmedCount = confirmed,
            ExternalConfirmedCount = external,
            Status = status,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return occurrence.Id;
    }

    private static async Task InsertConfirmedReservationAsync(MatchTestFactory factory, Guid occurrenceId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var now = DateTimeOffset.UtcNow;
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = MatchReservationStatus.Confirmed,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> MatchIdByCodeAsync(MatchTestFactory factory, string code)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.ShareCode == code).Select(m => m.Id).SingleAsync();
    }

    private static Task<HttpResponseMessage> GetShareAsync(
        HttpClient client,
        string code,
        string? occurrenceId = null,
        string? authorization = null)
    {
        var url = SharePath + code + (occurrenceId is null ? string.Empty : "?occurrenceId=" + Uri.EscapeDataString(occurrenceId));
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        return client.SendAsync(request);
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    /// <summary>Problem Details sem <c>traceId</c>/<c>instance</c>, em forma canônica para comparar corpos.</summary>
    private static async Task<string> NormalizedProblemAsync(HttpResponseMessage response)
    {
        using var json = await JsonAsync(response);
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in json.RootElement.EnumerateObject())
        {
            if (property.Name is not ("traceId" or "instance"))
            {
                fields[property.Name] = property.Value.GetRawText();
            }
        }

        return JsonSerializer.Serialize(fields);
    }

    /// <summary>Host com o limite <c>PublicShare</c> sobrescrito (mesmo padrão de <c>ChatTestFactory</c>).</summary>
    private sealed class PublicSharePermitFactory(string permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:PublicShare:PermitLimit", permitLimit);
        }
    }
}
