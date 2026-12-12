using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0016, Fatia 1 (`.plans/0016-interactive-map-plan.md`, R1/R7): a
/// listagem devolve `latitude`/`longitude` **aproximadas** (2 casas decimais,
/// ≈ 1,1 km) para o pin do mapa e `distanceKm` com 1 casa. A coordenada
/// armazenada nunca sai, e os outros endpoints continuam sem coordenada.
///
/// Fixtures entram direto via <see cref="Fecha11DbContext"/> com coordenadas
/// conhecidas e de **mais de 2 casas** (o geocodificador de dev usa um ponto
/// fixo de 4 casas, o que tornaria fraca a prova de que o valor armazenado não
/// vaza). Cada teste usa um dia próprio (`startsOnDate`), então a consulta só
/// enxerga as fixtures do próprio teste.
/// </summary>
public sealed class MatchMapCoordinatesTests
{
    /// <summary>Base de datas futuras distantes, separada de <c>MatchLocationDiscoveryTests</c> (700) e <c>MatchDiscoveryFiltersTests</c> (400).</summary>
    private static readonly DateOnly DayBase = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(900);

    private static DateOnly Day(int slot) => DayBase.AddDays(slot);

    private const double RefLat = -23.561414;
    private const double RefLng = -46.655881;

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Inv(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static DateTimeOffset AtLocal(DateOnly day, int hour) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.FromHours(-3)).ToUniversalTime();

    private static (double Lat, double Lng) OffsetNorth(double northKm) =>
        (RefLat + northKm / 111.195, RefLng);

    [Fact]
    public async Task Listing_returns_coordinates_rounded_to_two_decimals_and_never_the_stored_value()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-round");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(1);
            // Mais de 2 casas nas duas coordenadas: o valor armazenado tem de ficar de fora.
            await InsertAsync(factory, userId, AtLocal(day, 10), (-23.55052, -46.633308));

            var (body, items) = await ListAsync(client, token, $"startsOnDate={Iso(day)}");

            var item = Assert.Single(items);
            Assert.Equal(-23.55, item.Latitude);
            Assert.Equal(-46.63, item.Longitude);
            Assert.DoesNotContain("-23.55052", body, StringComparison.Ordinal);
            Assert.DoesNotContain("46.633308", body, StringComparison.Ordinal);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Coordinate_midpoints_round_away_from_zero_for_negative_values()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-midpoint");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(2);
            // -23.125 e -46.375 são exatamente representáveis em binário (frações de 1/8):
            // o meio-ponto é real, sem erro de representação. AwayFromZero → -23.13 / -46.38
            // (ToEven daria -23.12 / -46.38; truncar daria -23.12 / -46.37).
            await InsertAsync(factory, userId, AtLocal(day, 10), (-23.125, -46.375));

            var (_, items) = await ListAsync(client, token, $"startsOnDate={Iso(day)}");

            var item = Assert.Single(items);
            Assert.Equal(-23.13, item.Latitude);
            Assert.Equal(-46.38, item.Longitude);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Distance_has_one_decimal_but_sorting_still_uses_the_real_distance()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-distance");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(3);

            // 5,00 km e 5,02 km ao norte da referência: os dois arredondam para 5,0 km,
            // então só a ordenação pelo ST_Distance real (não pelo valor arredondado)
            // põe a mais próxima primeiro. Inseridas na ordem inversa, e a mais
            // próxima começa mais tarde, para a ordem não vir do horário nem do insert.
            var farther = await InsertAsync(factory, userId, AtLocal(day, 9), OffsetNorth(5.02));
            var nearer = await InsertAsync(factory, userId, AtLocal(day, 11), OffsetNorth(5.00));

            var filter = $"startsOnDate={Iso(day)}&lat={Inv(RefLat)}&lng={Inv(RefLng)}&sortBy=Distance";
            var (_, items) = await ListAsync(client, token, filter);

            Assert.Equal(new List<Guid> { nearer.OccurrenceId, farther.OccurrenceId }, items.Select(item => item.OccurrenceId).ToList());
            foreach (var item in items)
            {
                Assert.NotNull(item.DistanceKm);
                Assert.Equal(5.0, item.DistanceKm.Value);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Distance_is_rounded_to_one_decimal_and_stays_null_without_reference_location()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-onedecimal");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(4);
            // Largo da Batata: ≈ 3,76 km da Paulista (mesma fixture de MatchLocationDiscoveryTests).
            await InsertAsync(factory, userId, AtLocal(day, 10), (-23.567600, -46.692100));

            var (_, withLocation) = await ListAsync(client, token, $"startsOnDate={Iso(day)}&lat={Inv(RefLat)}&lng={Inv(RefLng)}");
            var near = Assert.Single(withLocation);
            Assert.NotNull(near.DistanceKm);
            Assert.InRange(near.DistanceKm.Value, 3.25, 4.25);
            Assert.True(
                Math.Abs(near.DistanceKm.Value * 10 - Math.Round(near.DistanceKm.Value * 10)) < 1e-9,
                $"distanceKm deveria ter 1 casa decimal, veio {near.DistanceKm.Value:R}");

            var (_, withoutLocation) = await ListAsync(client, token, $"startsOnDate={Iso(day)}");
            var plain = Assert.Single(withoutLocation);
            Assert.Null(plain.DistanceKm);
            // Sem localização de referência o pin continua existindo (coordenada aproximada).
            Assert.Equal(-23.57, plain.Latitude);
            Assert.Equal(-46.69, plain.Longitude);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Occurrences_of_the_same_match_share_the_same_approximate_coordinate()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-series");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(5);
            var inserted = await InsertAsync(factory, userId, AtLocal(day, 10), (-23.55052, -46.633308));
            await AddOccurrenceAsync(factory, inserted.MatchId, AtLocal(day, 14));

            var (_, items) = await ListAsync(client, token, $"startsOnDate={Iso(day)}");

            Assert.Equal(2, items.Count);
            Assert.All(items, item =>
            {
                Assert.Equal(-23.55, item.Latitude);
                Assert.Equal(-46.63, item.Longitude);
            });
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_and_preview_keep_returning_no_coordinates()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("map-others");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(6);
            var inserted = await InsertAsync(factory, userId, AtLocal(day, 10), (-23.55052, -46.633308));

            // R7: só a listagem ganhou coordenada aproximada; detalhes e preview seguem sem.
            var details = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}/{inserted.MatchId}");
            details.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var detailsResponse = await client.SendAsync(details);
            Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);
            AssertNoCoordinates(await detailsResponse.Content.ReadAsStringAsync());

            using var previewResponse = await client.GetAsync($"{MatchesPath}/{inserted.MatchId}/preview");
            Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
            AssertNoCoordinates(await previewResponse.Content.ReadAsStringAsync());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    private static void AssertNoCoordinates(string body)
    {
        using var json = JsonDocument.Parse(body);
        foreach (var property in json.RootElement.EnumerateObject())
        {
            Assert.False(string.Equals(property.Name, "latitude", StringComparison.OrdinalIgnoreCase), "resposta não deveria ter latitude");
            Assert.False(string.Equals(property.Name, "longitude", StringComparison.OrdinalIgnoreCase), "resposta não deveria ter longitude");
        }

        Assert.DoesNotContain("-23.55052", body, StringComparison.Ordinal);
        Assert.DoesNotContain("46.633308", body, StringComparison.Ordinal);
    }

    private sealed record Listed(Guid OccurrenceId, double? DistanceKm, double Latitude, double Longitude);

    private sealed record Inserted(Guid MatchId, Guid OccurrenceId);

    private static async Task<(string Body, List<Listed> Items)> ListAsync(HttpClient client, string token, string filter)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}?{filter}&page=1&pageSize=50");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var items = new List<Listed>();
        foreach (var element in json.RootElement.GetProperty("items").EnumerateArray())
        {
            var distance = element.GetProperty("distanceKm");
            items.Add(new Listed(
                element.GetProperty("occurrenceId").GetGuid(),
                distance.ValueKind == JsonValueKind.Null ? null : distance.GetDouble(),
                element.GetProperty("latitude").GetDouble(),
                element.GetProperty("longitude").GetDouble()));
        }

        return (body, items);
    }

    private static async Task<Inserted> InsertAsync(
        MatchTestFactory factory,
        Guid organizerId,
        DateTimeOffset startsAt,
        (double Lat, double Lng) at)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida do mapa",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            PricePerParticipant = null,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var occurrence = NewOccurrence(match.Id, startsAt);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id, at.Lat, at.Lng));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return new Inserted(match.Id, occurrence.Id);
    }

    private static async Task AddOccurrenceAsync(MatchTestFactory factory, Guid matchId, DateTimeOffset startsAt)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchOccurrence>().Add(NewOccurrence(matchId, startsAt));
        await db.SaveChangesAsync();
    }

    private static MatchOccurrence NewOccurrence(Guid matchId, DateTimeOffset startsAt) => new()
    {
        Id = Guid.NewGuid(),
        MatchId = matchId,
        StartsAt = startsAt,
        EndsAt = startsAt.AddHours(2),
        TotalCapacity = 10,
        MinimumPlayers = 1,
        Status = MatchOccurrenceStatus.Active,
    };
}
