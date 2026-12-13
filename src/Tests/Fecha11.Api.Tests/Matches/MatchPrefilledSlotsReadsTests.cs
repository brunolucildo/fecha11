using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0033 (fatia 3, R3/R10/R11): vagas pela soma
/// (<c>TotalCapacity - ConfirmedCount - ExternalConfirmedCount</c>) em todas as leituras
/// (<c>GET /matches</c>, <c>GET /matches/{id}</c>, Minhas partidas e Minhas reservas) e
/// <c>prefilledSlots</c> só para o organizador. Cada teste usa um dia distante próprio
/// (<c>startsOnDate</c>) para isolar a partida do restante do banco.
/// </summary>
public sealed class MatchPrefilledSlotsReadsTests
{
    private static readonly string[] AnonymousItemKeys =
    [
        "matchId", "occurrenceId", "name", "sportCategoryId", "competitionLevelId",
        "startsAt", "endsAt", "isFree", "pricePerParticipant", "totalCapacity",
        "availableSlots", "coverImageUrl", "distanceKm", "organizerRating",
        "fromMyGroups", "isFeatured",
    ];

    private static DateOnly NewDay() => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(700 + Random.Shared.Next(0, 3000));

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset At(DateOnly day) => new(day.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);

    private static async Task<(Guid MatchId, Guid OccurrenceId)> CreateAsync(
        MatchTestFactory factory, HttpClient client, string token, DateOnly day, int capacity, int? prefilled)
    {
        var body = ValidBody();
        body["startsAt"] = At(day);
        body["endsAt"] = At(day).AddHours(2);
        body["totalCapacity"] = capacity;
        body["minimumPlayers"] = 2;
        if (prefilled is not null)
        {
            body["prefilledSlots"] = prefilled;
        }

        using var response = await PostMatchAsync(client, body, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var matchId = json.RootElement.GetProperty("id").GetGuid();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var occurrenceId = await db.Set<MatchOccurrence>().AsNoTracking()
            .Where(o => o.MatchId == matchId).Select(o => o.Id).SingleAsync();
        return (matchId, occurrenceId);
    }

    private static async Task<JsonElement> GetAsync(HttpClient client, string url, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static JsonElement[] Items(JsonElement root) => root.GetProperty("items").EnumerateArray().ToArray();

    private static async Task CleanupBothAsync(MatchTestFactory factory, params string[] emails)
    {
        foreach (var email in emails)
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Fifteen_with_eight_prefilled_shows_seven_open_slots_in_every_read()
    {
        var organizerEmail = UniqueEmail("pf-reads-org");
        var playerEmail = UniqueEmail("pf-reads-pl");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var day = NewDay();
            var (matchId, occurrenceId) = await CreateAsync(factory, client, organizerToken, day, 15, 8);
            await ListReservationsTestSupport.InsertReservationAsync(
                factory, occurrenceId, playerId, MatchReservationStatus.Pending,
                ListReservationsTestSupport.BaseCreatedAt, ListReservationsTestSupport.BaseCreatedAt);

            var list = Items(await GetAsync(client, $"{MatchesPath}?startsOnDate={Iso(day)}&pageSize=50", playerToken));
            var listed = Assert.Single(list, i => i.GetProperty("matchId").GetGuid() == matchId);
            Assert.Equal(7, listed.GetProperty("availableSlots").GetInt32());
            Assert.Equal(15, listed.GetProperty("totalCapacity").GetInt32());

            var details = await GetAsync(client, $"{MatchesPath}/{matchId}", organizerToken);
            Assert.Equal(7, details.GetProperty("availableSlots").GetInt32());
            Assert.Equal(1, details.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(8, details.GetProperty("prefilledSlots").GetInt32());
            var detailOccurrence = Assert.Single(details.GetProperty("occurrences").EnumerateArray());
            Assert.Equal(7, detailOccurrence.GetProperty("availableSlots").GetInt32());
            Assert.Equal(8, detailOccurrence.GetProperty("prefilledSlots").GetInt32());

            var asPlayer = await GetAsync(client, $"{MatchesPath}/{matchId}", playerToken);
            Assert.Equal(7, asPlayer.GetProperty("availableSlots").GetInt32());
            Assert.Equal(1, asPlayer.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(JsonValueKind.Null, asPlayer.GetProperty("prefilledSlots").ValueKind);
            var playerOccurrence = Assert.Single(asPlayer.GetProperty("occurrences").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, playerOccurrence.GetProperty("prefilledSlots").ValueKind);

            var mine = Items(await GetAsync(client, "/api/v1/me/matches?pageSize=50", organizerToken));
            var mineItem = Assert.Single(mine, i => i.GetProperty("occurrenceId").GetGuid() == occurrenceId);
            Assert.Equal(7, mineItem.GetProperty("availableSlots").GetInt32());
            Assert.Equal(1, mineItem.GetProperty("confirmedCount").GetInt32());

            var reservations = Items(await GetAsync(client, "/api/v1/me/reservations?section=Pending&pageSize=50", playerToken));
            var reservation = Assert.Single(reservations, i => i.GetProperty("occurrenceId").GetGuid() == occurrenceId);
            Assert.Equal(7, reservation.GetProperty("availableSlots").GetInt32());
            Assert.Equal(15, reservation.GetProperty("totalCapacity").GetInt32());
            Assert.Equal(1, reservation.GetProperty("confirmedCount").GetInt32());
        }
        finally
        {
            await CleanupBothAsync(factory, organizerEmail, playerEmail);
        }
    }

    [Fact]
    public async Task Fifteen_of_fifteen_has_zero_slots_leaves_the_available_filter_and_keeps_confirmed_count()
    {
        var email = UniqueEmail("pf-reads-full");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = NewDay();
            var (matchId, _) = await CreateAsync(factory, client, token, day, 15, 15);

            var all = Items(await GetAsync(client, $"{MatchesPath}?startsOnDate={Iso(day)}&pageSize=50", token));
            var item = Assert.Single(all, i => i.GetProperty("matchId").GetGuid() == matchId);
            Assert.Equal(0, item.GetProperty("availableSlots").GetInt32());

            var open = Items(await GetAsync(client, $"{MatchesPath}?startsOnDate={Iso(day)}&hasAvailableSlots=true&pageSize=50", token));
            Assert.DoesNotContain(open, i => i.GetProperty("matchId").GetGuid() == matchId);

            var details = await GetAsync(client, $"{MatchesPath}/{matchId}", token);
            Assert.Equal(0, details.GetProperty("availableSlots").GetInt32());
            Assert.Equal(1, details.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(15, details.GetProperty("prefilledSlots").GetInt32());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Availability_sort_uses_the_sum_not_capacity_minus_confirmed_only()
    {
        var email = UniqueEmail("pf-reads-sort");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = NewDay();
            // A: 15 de capacidade, 8 pré-preenchidos -> 7 vagas (14 sem os externos).
            var (matchA, _) = await CreateAsync(factory, client, token, day, 15, 8);
            // B: 10 de capacidade, sem pré-preenchimento -> 9 vagas.
            var (matchB, _) = await CreateAsync(factory, client, token, day, 10, null);

            var sorted = Items(await GetAsync(client, $"{MatchesPath}?startsOnDate={Iso(day)}&sortBy=Availability&pageSize=50", token))
                .Select(i => i.GetProperty("matchId").GetGuid())
                .ToList();

            Assert.True(sorted.IndexOf(matchB) >= 0 && sorted.IndexOf(matchA) >= 0);
            Assert.True(sorted.IndexOf(matchB) < sorted.IndexOf(matchA), "B (9 vagas) deve vir antes de A (7 vagas).");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Anonymous_list_keeps_the_same_public_key_set_for_a_prefilled_match()
    {
        var email = UniqueEmail("pf-reads-anon");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = NewDay();
            var (matchId, _) = await CreateAsync(factory, client, token, day, 15, 8);

            var items = Items(await GetAsync(client, $"{MatchesPath}?startsOnDate={Iso(day)}&pageSize=50", token: null));
            var item = Assert.Single(items, i => i.GetProperty("matchId").GetGuid() == matchId);

            Assert.Equal(
                AnonymousItemKeys.OrderBy(k => k, StringComparer.Ordinal),
                item.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal(7, item.GetProperty("availableSlots").GetInt32());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }
}
