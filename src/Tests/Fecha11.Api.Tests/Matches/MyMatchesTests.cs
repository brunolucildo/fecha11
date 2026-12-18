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
/// Integração de <c>GET /api/v1/me/matches</c> (spec 0012, fatia 2: "Minhas
/// Organizadas") contra Postgres real. Estados de data/status entram direto no
/// banco; o fluxo de solicitação, aprovação, rejeição, cancelamento e remoção usa
/// os endpoints HTTP reais (0010/0011) para validar <c>pendingCount</c> e
/// <c>confirmedCount</c>.
/// </summary>
public sealed class MyMatchesTests
{
    private const string EndpointPath = "/api/v1/me/matches";
    private const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";

    private static readonly string[] TopLevelKeys = ["items", "page", "pageSize", "hasNextPage"];

    private static readonly string[] ItemKeys =
    [
        "matchId", "occurrenceId", "name", "sportCategoryId", "startsAt", "city", "state",
        "matchStatus", "occurrenceStatus", "totalCapacity", "confirmedCount", "availableSlots", "pendingCount", "shareCode",
        "neighborhood", "isSeries",
    ];

    private sealed record Actors(
        Guid OrganizerId,
        string OrganizerToken,
        string OrganizerEmail,
        Guid PlayerId,
        string PlayerToken,
        string PlayerEmail);

    private sealed record View(
        Guid MatchId,
        Guid OccurrenceId,
        string Name,
        string SportCategoryId,
        DateTimeOffset StartsAt,
        string City,
        string State,
        string MatchStatus,
        string OccurrenceStatus,
        int TotalCapacity,
        int ConfirmedCount,
        int AvailableSlots,
        int PendingCount);

    private sealed record PageResult(IReadOnlyList<View> Items, int Page, int PageSize, bool HasNextPage);

    // ---------- helpers ----------

    private static DateTimeOffset Future(int days) => new(DateTime.UtcNow.Date.AddDays(days).AddHours(20), TimeSpan.Zero);

    private static DateTimeOffset Past(int days) => new(DateTime.UtcNow.Date.AddDays(-days).AddHours(20), TimeSpan.Zero);

    private static async Task<Actors> CreateActorsAsync(MatchTestFactory factory, HttpClient client, string tag)
    {
        var organizerEmail = UniqueEmail($"mm-{tag}-org");
        var playerEmail = UniqueEmail($"mm-{tag}-p");
        var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
        var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
        return new Actors(organizerId, organizerToken, organizerEmail, playerId, playerToken, playerEmail);
    }

    private static async Task CleanupActorsAsync(MatchTestFactory factory, Actors actors)
    {
        await CleanupAsync(factory, actors.OrganizerEmail);
        await CleanupAsync(factory, actors.PlayerEmail);
    }

    private static async Task<(HttpStatusCode Status, string Raw)> GetAsync(HttpClient client, string? token, string? query)
    {
        var url = EndpointPath + (query is null ? string.Empty : "?" + query);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static List<View> ParseItems(JsonElement items) =>
        items.EnumerateArray()
            .Select(item => new View(
                item.GetProperty("matchId").GetGuid(),
                item.GetProperty("occurrenceId").GetGuid(),
                item.GetProperty("name").GetString()!,
                item.GetProperty("sportCategoryId").GetString()!,
                item.GetProperty("startsAt").GetDateTimeOffset(),
                item.GetProperty("city").GetString()!,
                item.GetProperty("state").GetString()!,
                item.GetProperty("matchStatus").GetString()!,
                item.GetProperty("occurrenceStatus").GetString()!,
                item.GetProperty("totalCapacity").GetInt32(),
                item.GetProperty("confirmedCount").GetInt32(),
                item.GetProperty("availableSlots").GetInt32(),
                item.GetProperty("pendingCount").GetInt32()))
            .ToList();

    private static PageResult ParsePage(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        var root = json.RootElement;
        return new PageResult(
            ParseItems(root.GetProperty("items")),
            root.GetProperty("page").GetInt32(),
            root.GetProperty("pageSize").GetInt32(),
            root.GetProperty("hasNextPage").GetBoolean());
    }

    private static async Task<PageResult> ListPageAsync(HttpClient client, string token, string section, int page = 1, int pageSize = 50)
    {
        var (status, raw) = await GetAsync(client, token, $"section={section}&page={page}&pageSize={pageSize}");
        Assert.Equal(HttpStatusCode.OK, status);
        return ParsePage(raw);
    }

    /// <summary>Percorre todas as páginas de uma seção (pageSize 50) e devolve os itens na ordem recebida.</summary>
    private static async Task<List<View>> AllItemsAsync(HttpClient client, string token, string section)
    {
        var all = new List<View>();
        var page = 1;
        while (true)
        {
            var result = await ListPageAsync(client, token, section, page, 50);
            all.AddRange(result.Items);
            if (!result.HasNextPage)
            {
                return all;
            }

            page++;
            Assert.True(page < 500, "Paginação não terminou.");
        }
    }

    private static async Task<View> SingleActiveItemAsync(HttpClient client, string token, Guid occurrenceId)
    {
        var matches = (await AllItemsAsync(client, token, "Active"))
            .Where(item => item.OccurrenceId == occurrenceId)
            .ToList();
        Assert.Single(matches);
        return matches[0];
    }

    private static async Task<Guid> OccurrenceOfMatchAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.MatchId == matchId)
            .Select(occurrence => occurrence.Id)
            .SingleAsync();
    }

    /// <summary>Cria a partida pelo <c>POST</c> real (sem faixa etária, para o jogador solicitar sem perfil).</summary>
    private static async Task<(Guid MatchId, Guid OccurrenceId)> CreateMatchOverHttpAsync(
        MatchTestFactory factory,
        HttpClient client,
        string token,
        Action<Dictionary<string, object?>>? customize = null)
    {
        var body = ValidBody();
        body["minAge"] = null;
        body["maxAge"] = null;
        customize?.Invoke(body);

        using var response = await PostMatchAsync(client, body, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var matchId = json.RootElement.GetProperty("id").GetGuid();
        return (matchId, await OccurrenceOfMatchAsync(factory, matchId));
    }

    private static async Task<Guid> RequestAsync(MatchTestFactory factory, HttpClient client, Guid matchId, Guid occurrenceId, string token)
    {
        using var response = await ReservationTestSupport.PostReservationAsync(client, matchId, occurrenceId, token);
        var outcome = await ReservationTestSupport.ReadOutcomeAsync(response);
        Assert.Equal(HttpStatusCode.Created, outcome.Status);
        Assert.NotNull(outcome.ReservationId);
        return outcome.ReservationId!.Value;
    }

    private static async Task ReviewAsync(HttpClient client, string action, Guid matchId, Guid occurrenceId, Guid reservationId, string token)
    {
        using var response = await ReviewReservationTestSupport.PostReviewAsync(client, action, matchId, occurrenceId, reservationId, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Ocorrência extra de uma partida existente (partida recorrente: 0013 ainda não existe).</summary>
    private static async Task<Guid> AddOccurrenceAsync(MatchTestFactory factory, Guid matchId, DateTimeOffset startsAt, MatchOccurrenceStatus status = MatchOccurrenceStatus.Active)
    {
        var occurrenceId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchOccurrence>().Add(new MatchOccurrence
        {
            Id = occurrenceId,
            MatchId = matchId,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 4,
            MinimumPlayers = 1,
            ConfirmedCount = 0,
            Status = status,
        });
        await db.SaveChangesAsync();
        return occurrenceId;
    }

    private static async Task<Guid> InsertReservationAsync(
        MatchTestFactory factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status) =>
        await ListReservationsTestSupport.InsertReservationAsync(factory, occurrenceId, userId, status, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    private static async Task SetConfirmedCountAsync(MatchTestFactory factory, Guid occurrenceId, int confirmedCount)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchOccurrence>()
            .Where(occurrence => occurrence.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(occurrence => occurrence.ConfirmedCount, confirmedCount));
    }

    private static void AssertExactKeys(JsonElement element, IEnumerable<string> expected)
    {
        var actual = element.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal).ToArray(), actual);
    }

    // ---------- autenticação e validação ----------

    [Fact]
    public async Task Without_token_returns_401()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        var (status, _) = await GetAsync(client, null, null);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("section=xyz")]
    public async Task Unverified_user_returns_403_email_not_verified(string? query)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var unverifiedEmail = UniqueEmail("mm-unverified");

        try
        {
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var token = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);

            var (status, raw) = await GetAsync(client, token, query);

            Assert.Equal(HttpStatusCode.Forbidden, status);
            using var json = JsonDocument.Parse(raw);
            Assert.Equal(EmailNotVerifiedType, json.RootElement.GetProperty("type").GetString());
        }
        finally
        {
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    [Theory]
    [InlineData("section=xyz")]
    [InlineData("section=active")]
    [InlineData("section=past ")]
    [InlineData("section=99")]
    [InlineData("section=PAST")]
    [InlineData("section=Confirmed")]
    public async Task Invalid_section_returns_400(string query)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("mm-badsection");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var (status, _) = await GetAsync(client, token, query);

            Assert.Equal(HttpStatusCode.BadRequest, status);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Missing_or_empty_section_defaults_to_active()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "default");

        try
        {
            var active = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(10));
            var past = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(3));

            foreach (var query in new[] { (string?)null, "section=", "page=1" })
            {
                var (status, raw) = await GetAsync(client, actors.OrganizerToken, query);

                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Equal(new[] { active.OccurrenceId }, ParsePage(raw).Items.Select(i => i.OccurrenceId).ToArray());
                Assert.DoesNotContain(past.OccurrenceId, ParsePage(raw).Items.Select(i => i.OccurrenceId));
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- classificação e ordem ----------

    [Fact]
    public async Task Active_contains_only_active_match_with_active_future_occurrence()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "classify");

        try
        {
            var active = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(5));
            var cancelledMatch = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, matchStatus: MatchStatus.Cancelled, startsAt: Future(10));
            var cancelledOccurrence = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, occurrenceStatus: MatchOccurrenceStatus.Cancelled, startsAt: Future(12));
            var passed = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(5));

            var activeIds = (await AllItemsAsync(client, actors.OrganizerToken, "Active")).Select(i => i.OccurrenceId).ToArray();
            var pastIds = (await AllItemsAsync(client, actors.OrganizerToken, "Past")).Select(i => i.OccurrenceId).ToArray();

            Assert.Equal(new[] { active.OccurrenceId }, activeIds);
            // Past: StartsAt descendente (futuras canceladas primeiro, depois a passada).
            Assert.Equal(new[] { cancelledOccurrence.OccurrenceId, cancelledMatch.OccurrenceId, passed.OccurrenceId }, pastIds);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Active_orders_by_starts_at_ascending_and_ties_by_occurrence_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "order-active");

        try
        {
            var late = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(20));
            var tieA = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(10));
            var tieB = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(10));
            var early = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(3));

            var ids = (await AllItemsAsync(client, actors.OrganizerToken, "Active")).Select(i => i.OccurrenceId).ToList();

            var tie = ListReservationsTestSupport.OrderByIdLikePostgres(new[] { tieA.OccurrenceId, tieB.OccurrenceId });
            Assert.Equal(new[] { early.OccurrenceId, tie[0], tie[1], late.OccurrenceId }, ids);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Past_orders_by_starts_at_descending_and_ties_by_occurrence_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "order-past");

        try
        {
            var oldest = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(9));
            var tieA = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(2));
            var tieB = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(2));
            var newest = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(1));

            var ids = (await AllItemsAsync(client, actors.OrganizerToken, "Past")).Select(i => i.OccurrenceId).ToList();

            var tie = ListReservationsTestSupport.OrderByIdLikePostgres(new[] { tieA.OccurrenceId, tieB.OccurrenceId });
            Assert.Equal(new[] { newest.OccurrenceId, tie[0], tie[1], oldest.OccurrenceId }, ids);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Recurring_match_lists_each_occurrence_as_its_own_item()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "recurring");

        try
        {
            var first = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(5));
            var second = await AddOccurrenceAsync(factory, first.MatchId, Future(6));
            var third = await AddOccurrenceAsync(factory, first.MatchId, Future(7));
            var passed = await AddOccurrenceAsync(factory, first.MatchId, Past(4));

            var active = await AllItemsAsync(client, actors.OrganizerToken, "Active");
            var past = await AllItemsAsync(client, actors.OrganizerToken, "Past");

            Assert.Equal(new[] { first.OccurrenceId, second, third }, active.Select(i => i.OccurrenceId).ToArray());
            Assert.Equal(new[] { first.MatchId, first.MatchId, first.MatchId }, active.Select(i => i.MatchId).ToArray());
            Assert.Equal(new[] { passed }, past.Select(i => i.OccurrenceId).ToArray());
            Assert.Equal(first.MatchId, past[0].MatchId);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Empty_sections_return_200_with_empty_items()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "empty");

        try
        {
            foreach (var section in new[] { "Active", "Past" })
            {
                var (status, raw) = await GetAsync(client, actors.OrganizerToken, $"section={section}");

                Assert.Equal(HttpStatusCode.OK, status);
                var page = ParsePage(raw);
                Assert.Empty(page.Items);
                Assert.False(page.HasNextPage);
                Assert.Equal(1, page.Page);
                Assert.Equal(20, page.PageSize);
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- pendingCount e confirmedCount ----------

    [Fact]
    public async Task Pending_and_confirmed_counts_follow_the_real_request_and_review_flow()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "flow");
        var secondPlayerEmail = UniqueEmail("mm-flow-p2");
        var thirdPlayerEmail = UniqueEmail("mm-flow-p3");
        var (_, secondPlayerToken) = await CreateVerifiedUserAsync(factory, client, secondPlayerEmail);
        var (_, thirdPlayerToken) = await CreateVerifiedUserAsync(factory, client, thirdPlayerEmail);

        try
        {
            var (matchId, occurrenceId) = await CreateMatchOverHttpAsync(factory, client, actors.OrganizerToken);

            var first = await RequestAsync(factory, client, matchId, occurrenceId, actors.PlayerToken);
            var second = await RequestAsync(factory, client, matchId, occurrenceId, secondPlayerToken);
            var third = await RequestAsync(factory, client, matchId, occurrenceId, thirdPlayerToken);

            var item = await SingleActiveItemAsync(client, actors.OrganizerToken, occurrenceId);
            Assert.Equal((1, 3, 9), (item.ConfirmedCount, item.PendingCount, item.AvailableSlots));

            await ReviewAsync(client, "approve", matchId, occurrenceId, first, actors.OrganizerToken);
            item = await SingleActiveItemAsync(client, actors.OrganizerToken, occurrenceId);
            Assert.Equal((2, 2, 8), (item.ConfirmedCount, item.PendingCount, item.AvailableSlots));

            await ReviewAsync(client, "reject", matchId, occurrenceId, second, actors.OrganizerToken);
            item = await SingleActiveItemAsync(client, actors.OrganizerToken, occurrenceId);
            Assert.Equal((2, 1, 8), (item.ConfirmedCount, item.PendingCount, item.AvailableSlots));

            await ReviewAsync(client, "cancel", matchId, occurrenceId, third, thirdPlayerToken);
            item = await SingleActiveItemAsync(client, actors.OrganizerToken, occurrenceId);
            Assert.Equal((2, 0, 8), (item.ConfirmedCount, item.PendingCount, item.AvailableSlots));

            await ReviewAsync(client, "remove", matchId, occurrenceId, first, actors.OrganizerToken);
            item = await SingleActiveItemAsync(client, actors.OrganizerToken, occurrenceId);
            Assert.Equal((1, 0, 9), (item.ConfirmedCount, item.PendingCount, item.AvailableSlots));
        }
        finally
        {
            await CleanupAsync(factory, secondPlayerEmail);
            await CleanupAsync(factory, thirdPlayerEmail);
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Active_pending_count_counts_only_pending_reservations()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "pending-only");
        var extras = new[] { UniqueEmail("mm-po-a"), UniqueEmail("mm-po-b"), UniqueEmail("mm-po-c") };
        var users = new List<Guid>();
        foreach (var email in extras)
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            users.Add(userId);
        }

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 6, startsAt: Future(8));
            await InsertReservationAsync(factory, fixture.OccurrenceId, users[0], MatchReservationStatus.Pending);
            await InsertReservationAsync(factory, fixture.OccurrenceId, users[1], MatchReservationStatus.Rejected);
            await InsertReservationAsync(factory, fixture.OccurrenceId, users[2], MatchReservationStatus.Cancelled);

            var item = await SingleActiveItemAsync(client, actors.OrganizerToken, fixture.OccurrenceId);

            Assert.Equal(1, item.PendingCount);
            Assert.Equal(1, item.ConfirmedCount);
        }
        finally
        {
            foreach (var email in extras)
            {
                await CleanupAsync(factory, email);
            }

            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Pending_count_is_zero_in_past_even_with_pending_in_database()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "past-pending");
        var pendingEmail = UniqueEmail("mm-pp-user");

        try
        {
            var (pendingUserId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var passed = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Past(3));
            await InsertReservationAsync(factory, passed.OccurrenceId, pendingUserId, MatchReservationStatus.Pending);

            var cancelledMatch = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, matchStatus: MatchStatus.Cancelled, startsAt: Future(6));
            await InsertReservationAsync(factory, cancelledMatch.OccurrenceId, pendingUserId, MatchReservationStatus.Pending);

            var past = await AllItemsAsync(client, actors.OrganizerToken, "Past");

            Assert.Equal(2, past.Count);
            Assert.All(past, item => Assert.Equal(0, item.PendingCount));
        }
        finally
        {
            await CleanupAsync(factory, pendingEmail);
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Confirmed_count_includes_organizer_and_available_slots_is_total_minus_confirmed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "slots");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 5, startsAt: Future(9));
            await SetConfirmedCountAsync(factory, fixture.OccurrenceId, 3);

            var item = await SingleActiveItemAsync(client, actors.OrganizerToken, fixture.OccurrenceId);

            Assert.Equal(3, item.ConfirmedCount);
            Assert.Equal(5, item.TotalCapacity);
            Assert.Equal(item.TotalCapacity - item.ConfirmedCount, item.AvailableSlots);
            Assert.Equal(2, item.AvailableSlots);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Cancelling_match_over_http_moves_it_from_active_to_past_with_zero_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "cancel-http");

        try
        {
            var (matchId, occurrenceId) = await CreateMatchOverHttpAsync(factory, client, actors.OrganizerToken);
            await RequestAsync(factory, client, matchId, occurrenceId, actors.PlayerToken);
            Assert.Single(await AllItemsAsync(client, actors.OrganizerToken, "Active"));

            using (var cancel = await PostAsync(client, $"/api/v1/matches/{matchId}/cancel", actors.OrganizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            Assert.Empty(await AllItemsAsync(client, actors.OrganizerToken, "Active"));
            var past = await AllItemsAsync(client, actors.OrganizerToken, "Past");
            var item = Assert.Single(past);
            Assert.Equal(occurrenceId, item.OccurrenceId);
            Assert.Equal("Cancelled", item.MatchStatus);
            Assert.Equal("Cancelled", item.OccurrenceStatus);
            Assert.Equal(0, item.PendingCount);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- paginação ----------

    [Fact]
    public async Task Default_page_size_is_20_and_has_next_page_is_reported()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "page-default");

        try
        {
            for (var i = 0; i < 21; i++)
            {
                await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(40 + i));
            }

            var (status, raw) = await GetAsync(client, actors.OrganizerToken, "section=Active");
            Assert.Equal(HttpStatusCode.OK, status);
            var first = ParsePage(raw);
            Assert.Equal(20, first.Items.Count);
            Assert.Equal(1, first.Page);
            Assert.Equal(20, first.PageSize);
            Assert.True(first.HasNextPage);

            var second = await ListPageAsync(client, actors.OrganizerToken, "Active", page: 2, pageSize: 20);
            Assert.Single(second.Items);
            Assert.False(second.HasNextPage);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Walking_pages_returns_every_item_once_in_order()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "walk");

        try
        {
            var expected = new List<Guid>();
            for (var i = 1; i <= 5; i++)
            {
                var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(i));
                expected.Add(fixture.OccurrenceId);
            }

            var collected = new List<Guid>();
            var hasNextFlags = new List<bool>();
            for (var page = 1; page <= 3; page++)
            {
                var result = await ListPageAsync(client, actors.OrganizerToken, "Active", page, pageSize: 2);
                Assert.Equal(page, result.Page);
                Assert.Equal(2, result.PageSize);
                collected.AddRange(result.Items.Select(i => i.OccurrenceId));
                hasNextFlags.Add(result.HasNextPage);
            }

            Assert.Equal(expected, collected);
            Assert.Equal(collected.Distinct().Count(), collected.Count);
            Assert.Equal(new[] { true, true, false }, hasNextFlags);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Page_size_and_page_are_normalized_like_other_lists()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "normalize");

        try
        {
            foreach (var pageSize in new[] { "51", "0", "-3", "abc" })
            {
                var (status, raw) = await GetAsync(client, actors.OrganizerToken, $"section=Active&pageSize={pageSize}");
                Assert.Equal(HttpStatusCode.OK, status);
                var expectedSize = pageSize == "51" ? 50 : 20;
                Assert.Equal(expectedSize, ParsePage(raw).PageSize);
            }

            foreach (var page in new[] { "0", "-2", "abc" })
            {
                var (status, raw) = await GetAsync(client, actors.OrganizerToken, $"section=Active&page={page}");
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Equal(1, ParsePage(raw).Page);
            }

            var (farStatus, farRaw) = await GetAsync(client, actors.OrganizerToken, "section=Active&page=99999");
            Assert.Equal(HttpStatusCode.OK, farStatus);
            var far = ParsePage(farRaw);
            Assert.Equal(10_000, far.Page);
            Assert.Equal(20, far.PageSize);
            Assert.Empty(far.Items);
            Assert.False(far.HasNextPage);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- isolamento ----------

    [Fact]
    public async Task Another_organizer_does_not_see_matches_of_other_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actorsA = await CreateActorsAsync(factory, client, "iso-a");
        var organizerBEmail = UniqueEmail("mm-iso-b-org");

        try
        {
            var (organizerBId, organizerBToken) = await CreateVerifiedUserAsync(factory, client, organizerBEmail);
            var aActive = await ReservationTestSupport.InsertOccurrenceAsync(factory, actorsA.OrganizerId, totalCapacity: 4, startsAt: Future(5));
            var aPast = await ReservationTestSupport.InsertOccurrenceAsync(factory, actorsA.OrganizerId, totalCapacity: 4, startsAt: Past(5));
            var bActive = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerBId, totalCapacity: 4, startsAt: Future(6));

            var bActiveIds = (await AllItemsAsync(client, organizerBToken, "Active")).Select(i => i.OccurrenceId).ToArray();
            var bPastIds = (await AllItemsAsync(client, organizerBToken, "Past")).Select(i => i.OccurrenceId).ToArray();
            var aActiveIds = (await AllItemsAsync(client, actorsA.OrganizerToken, "Active")).Select(i => i.OccurrenceId).ToArray();
            var aPastIds = (await AllItemsAsync(client, actorsA.OrganizerToken, "Past")).Select(i => i.OccurrenceId).ToArray();

            Assert.Equal(new[] { bActive.OccurrenceId }, bActiveIds);
            Assert.Empty(bPastIds);
            Assert.Equal(new[] { aActive.OccurrenceId }, aActiveIds);
            Assert.Equal(new[] { aPast.OccurrenceId }, aPastIds);
        }
        finally
        {
            await CleanupAsync(factory, organizerBEmail);
            await CleanupActorsAsync(factory, actorsA);
        }
    }

    [Fact]
    public async Task Player_who_only_reserved_does_not_see_the_match_and_its_pending_only_counts_for_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "iso-player");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future(5));
            await RequestAsync(factory, client, fixture.MatchId, fixture.OccurrenceId, actors.PlayerToken);

            Assert.Empty(await AllItemsAsync(client, actors.PlayerToken, "Active"));
            Assert.Empty(await AllItemsAsync(client, actors.PlayerToken, "Past"));

            var organizerView = await SingleActiveItemAsync(client, actors.OrganizerToken, fixture.OccurrenceId);
            Assert.Equal(1, organizerView.PendingCount);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- contrato JSON ----------

    [Fact]
    public async Task Occurrence_starting_exactly_now_is_past_and_one_millisecond_later_is_active()
    {
        var now = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(20), TimeSpan.Zero);
        await using var factory = new MatchTestFactory(timeProvider: new FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "boundary");

        try
        {
            var atNow = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now);
            var afterNow = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now.AddMilliseconds(1));

            var activeIds = (await AllItemsAsync(client, actors.OrganizerToken, "Active")).Select(i => i.OccurrenceId).ToArray();
            var pastIds = (await AllItemsAsync(client, actors.OrganizerToken, "Past")).Select(i => i.OccurrenceId).ToArray();

            Assert.Equal(new[] { afterNow.OccurrenceId }, activeIds);
            Assert.Equal(new[] { atNow.OccurrenceId }, pastIds);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Organized_items_report_isSeries_true_for_series_and_false_for_single_match_with_neighborhood()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "series-flag");

        try
        {
            var (singleMatchId, singleOccurrenceId) = await CreateMatchOverHttpAsync(factory, client, actors.OrganizerToken, body =>
            {
                body["addressNeighborhood"] = "Consolação";
            });
            var seriesBody = ValidBody();
            seriesBody["minAge"] = null;
            seriesBody["maxAge"] = null;
            seriesBody["name"] = "Serie Organizadas";
            seriesBody["addressNeighborhood"] = "Pinheiros";
            seriesBody["recurrenceType"] = "Weekly";
            seriesBody["recurrenceCount"] = 2;
            using var createdSeries = await PostMatchAsync(client, seriesBody, actors.OrganizerToken);
            Assert.Equal(HttpStatusCode.Created, createdSeries.StatusCode);
            using var createdSeriesJson = JsonDocument.Parse(await createdSeries.Content.ReadAsStringAsync());
            var seriesMatchId = createdSeriesJson.RootElement.GetProperty("id").GetGuid();
            var seriesOccurrenceId = createdSeriesJson.RootElement.GetProperty("occurrences")
                .EnumerateArray().Select(o => o.GetProperty("occurrenceId").GetGuid()).First();

            var (status, raw) = await GetAsync(client, actors.OrganizerToken, "section=Active&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();

            var single = items.Single(i => i.GetProperty("occurrenceId").GetGuid() == singleOccurrenceId);
            Assert.Equal(singleMatchId, single.GetProperty("matchId").GetGuid());
            Assert.False(single.GetProperty("isSeries").GetBoolean());
            Assert.Equal("Consolação", single.GetProperty("neighborhood").GetString());

            var series = items.Single(i => i.GetProperty("occurrenceId").GetGuid() == seriesOccurrenceId);
            Assert.Equal(seriesMatchId, series.GetProperty("matchId").GetGuid());
            Assert.True(series.GetProperty("isSeries").GetBoolean());
            Assert.Equal("Pinheiros", series.GetProperty("neighborhood").GetString());
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Raw_json_has_exact_keys_and_no_sensitive_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "raw");

        try
        {
            var (matchId, occurrenceId) = await CreateMatchOverHttpAsync(factory, client, actors.OrganizerToken, body =>
            {
                body["addressStreet"] = "Rua Augusta, 123";
                body["addressNeighborhood"] = "Consolação";
                body["addressZipCode"] = "01305000";
            });
            await RequestAsync(factory, client, matchId, occurrenceId, actors.PlayerToken);

            var (status, raw) = await GetAsync(client, actors.OrganizerToken, "section=Active");
            Assert.Equal(HttpStatusCode.OK, status);

            using var json = JsonDocument.Parse(raw);
            AssertExactKeys(json.RootElement, TopLevelKeys);
            var first = json.RootElement.GetProperty("items")[0];
            AssertExactKeys(first, ItemKeys);

            Assert.Equal("São Paulo", first.GetProperty("city").GetString());
            Assert.Equal("SP", first.GetProperty("state").GetString());
            // Bairro é do próprio organizador (Organizadas, R10); partida única não é série.
            Assert.Equal("Consolação", first.GetProperty("neighborhood").GetString());
            Assert.False(first.GetProperty("isSeries").GetBoolean());

            foreach (var forbidden in new[] { "organizerId", "userId", "street", "zipCode", "latitude", "longitude", "displayName" })
            {
                Assert.DoesNotContain(forbidden, raw, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var forbiddenValue in new[] { "Augusta", "01305000", "Organizador", actors.OrganizerId.ToString(), actors.PlayerId.ToString() })
            {
                Assert.DoesNotContain(forbiddenValue, raw, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }
}
