using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Integração de <c>GET /api/v1/me/reservations</c> (spec 0012, fatia 1: "Minhas
/// Participações") contra Postgres real. Fixtures diretos no banco quando o
/// estado do teste é de data/status; o fluxo HTTP real só para autenticação.
/// </summary>
public sealed class MyReservationsTests
{
    private const string EndpointPath = "/api/v1/me/reservations";
    private const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";

    private static readonly string[] AllSections = ["Confirmed", "Pending", "History", "Cancelled"];

    private static readonly string[] ItemKeys =
    [
        "reservationId", "status", "reason", "matchId", "occurrenceId", "matchName", "sportCategoryId",
        "startsAt", "city", "state", "matchStatus", "occurrenceStatus", "isOrganizer",
        "availableSlots", "totalCapacity", "confirmedCount",
    ];

    private static readonly DateTimeOffset Base = ListReservationsTestSupport.BaseCreatedAt;

    private sealed record Actors(
        Guid OrganizerId,
        string OrganizerToken,
        string OrganizerEmail,
        Guid PlayerId,
        string PlayerToken,
        string PlayerEmail);

    private sealed record View(
        Guid ReservationId,
        string Status,
        string? Reason,
        Guid MatchId,
        Guid OccurrenceId,
        DateTimeOffset StartsAt,
        bool IsOrganizer,
        int AvailableSlots,
        int TotalCapacity,
        int ConfirmedCount);

    // ---------- helpers ----------

    private static DateTimeOffset Future() => new(DateTime.UtcNow.Date.AddDays(30).AddHours(20), TimeSpan.Zero);

    private static DateTimeOffset Past() => new(DateTime.UtcNow.Date.AddDays(-30).AddHours(20), TimeSpan.Zero);

    private static async Task<Actors> CreateActorsAsync(MatchTestFactory factory, HttpClient client, string tag)
    {
        var organizerEmail = UniqueEmail($"mr-{tag}-org");
        var playerEmail = UniqueEmail($"mr-{tag}-p");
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

    private static List<View> ParseItems(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => new View(
                item.GetProperty("reservationId").GetGuid(),
                item.GetProperty("status").GetString()!,
                item.GetProperty("reason").ValueKind == JsonValueKind.Null ? null : item.GetProperty("reason").GetString(),
                item.GetProperty("matchId").GetGuid(),
                item.GetProperty("occurrenceId").GetGuid(),
                item.GetProperty("startsAt").GetDateTimeOffset(),
                item.GetProperty("isOrganizer").GetBoolean(),
                item.GetProperty("availableSlots").GetInt32(),
                item.GetProperty("totalCapacity").GetInt32(),
                item.GetProperty("confirmedCount").GetInt32()))
            .ToList();
    }

    private static async Task<List<View>> ListSectionAsync(HttpClient client, string token, string section)
    {
        var (status, raw) = await GetAsync(client, token, $"section={section}&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, status);
        return ParseItems(raw);
    }

    /// <summary>Consulta as quatro seções e devolve em qual aparece a reserva (no máximo uma).</summary>
    private static async Task<(string? Section, View? View)> FindAsync(HttpClient client, string token, Guid reservationId)
    {
        string? found = null;
        View? foundView = null;
        foreach (var section in AllSections)
        {
            var matches = (await ListSectionAsync(client, token, section))
                .Where(item => item.ReservationId == reservationId)
                .ToList();

            Assert.True(matches.Count <= 1, $"Reserva duplicada na seção {section}.");
            if (matches.Count == 1)
            {
                Assert.True(found is null, $"Reserva aparece em mais de uma seção: {found} e {section}.");
                found = section;
                foundView = matches[0];
            }
        }

        return (found, foundView);
    }

    private static async Task<Guid> InsertReservationAsync(
        MatchTestFactory factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt) =>
        await ListReservationsTestSupport.InsertReservationAsync(factory, occurrenceId, userId, status, createdAt, updatedAt);

    private static async Task SetConfirmedCountAsync(MatchTestFactory factory, Guid occurrenceId, int confirmedCount)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchOccurrence>()
            .Where(occurrence => occurrence.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(occurrence => occurrence.ConfirmedCount, confirmedCount));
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
        var unverifiedEmail = UniqueEmail("mr-unverified");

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
    [InlineData("section=confirmed")]
    [InlineData("section=99")]
    [InlineData("section=PENDING")]
    public async Task Invalid_section_returns_400(string query)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("mr-badsection");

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
    public async Task Missing_or_empty_section_defaults_to_confirmed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "default");

        try
        {
            var confirmed = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var pending = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var confirmedId = await InsertReservationAsync(factory, confirmed.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);
            var pendingId = await InsertReservationAsync(factory, pending.OccurrenceId, actors.PlayerId, MatchReservationStatus.Pending, Base, Base);

            foreach (var query in new[] { (string?)null, "section=", "page=1" })
            {
                var (status, raw) = await GetAsync(client, actors.PlayerToken, query);

                Assert.Equal(HttpStatusCode.OK, status);
                var ids = ParseItems(raw).Select(item => item.ReservationId).ToList();
                Assert.Equal(new[] { confirmedId }, ids);
                Assert.DoesNotContain(pendingId, ids);
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- classificação (tabela I1, uma linha por reserva) ----------

    [Theory]
    // (1) status da reserva vence: Rejected/Cancelled/Removed -> Cancelled com reason = status
    [InlineData("Rejected", "Active", "Active", true, "Cancelled", "Rejected")]
    [InlineData("Cancelled", "Active", "Active", true, "Cancelled", "Cancelled")]
    [InlineData("Removed", "Active", "Active", true, "Cancelled", "Removed")]
    [InlineData("Rejected", "Active", "Active", false, "Cancelled", "Rejected")]
    // (3) Pending/Confirmed com partida ou ocorrência cancelada -> Cancelled/MatchCancelled
    [InlineData("Pending", "Cancelled", "Active", true, "Cancelled", "MatchCancelled")]
    [InlineData("Pending", "Active", "Cancelled", true, "Cancelled", "MatchCancelled")]
    [InlineData("Confirmed", "Cancelled", "Active", true, "Cancelled", "MatchCancelled")]
    [InlineData("Confirmed", "Active", "Cancelled", true, "Cancelled", "MatchCancelled")]
    // (3) Confirmed passada de partida cancelada (I2, premissa vetável) -> Cancelled/MatchCancelled, não History
    [InlineData("Confirmed", "Cancelled", "Active", false, "Cancelled", "MatchCancelled")]
    [InlineData("Confirmed", "Active", "Cancelled", false, "Cancelled", "MatchCancelled")]
    // (4) Confirmed aberta -> Confirmed; Confirmed passada -> History
    [InlineData("Confirmed", "Active", "Active", true, "Confirmed", null)]
    [InlineData("Confirmed", "Active", "Active", false, "History", null)]
    // (5) Pending aberta -> Pending; Pending passada -> Cancelled/Expired
    [InlineData("Pending", "Active", "Active", true, "Pending", null)]
    [InlineData("Pending", "Active", "Active", false, "Cancelled", "Expired")]
    // Waitlisted: nunca aparece em nenhuma seção (P1)
    [InlineData("Waitlisted", "Active", "Active", true, "None", null)]
    [InlineData("Waitlisted", "Active", "Active", false, "None", null)]
    public async Task Each_classification_row_lands_in_exactly_one_section(
        string reservationStatus,
        string matchStatus,
        string occurrenceStatus,
        bool future,
        string expectedSection,
        string? expectedReason)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "table");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
                factory,
                actors.OrganizerId,
                totalCapacity: 4,
                matchStatus: Enum.Parse<MatchStatus>(matchStatus),
                occurrenceStatus: Enum.Parse<MatchOccurrenceStatus>(occurrenceStatus),
                startsAt: future ? Future() : Past());

            var reservationId = await InsertReservationAsync(
                factory,
                fixture.OccurrenceId,
                actors.PlayerId,
                Enum.Parse<MatchReservationStatus>(reservationStatus),
                Base,
                Base.AddMinutes(1));

            var (section, view) = await FindAsync(client, actors.PlayerToken, reservationId);

            Assert.Equal(expectedSection, section ?? "None");
            Assert.Equal(expectedReason, view?.Reason);
            if (view is not null)
            {
                Assert.Equal(reservationStatus, view.Status);
                Assert.Equal(fixture.OccurrenceId, view.OccurrenceId);
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- P-F: uma terminal por ocorrência; reserva ativa esconde terminais ----------

    [Fact]
    public async Task Cancel_then_request_again_and_confirmed_shows_only_in_confirmed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "pf-rerequest");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var cancelledId = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Cancelled, Base, Base);
            var confirmedId = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base.AddDays(1), Base.AddDays(1));

            var confirmed = await ListSectionAsync(client, actors.PlayerToken, "Confirmed");
            var cancelled = await ListSectionAsync(client, actors.PlayerToken, "Cancelled");

            Assert.Equal(new[] { confirmedId }, confirmed.Select(item => item.ReservationId).ToArray());
            Assert.DoesNotContain(cancelledId, cancelled.Select(item => item.ReservationId));
            Assert.Empty(cancelled);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Active_reservation_hides_older_terminal_rows_of_the_same_occurrence()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "pf-active");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var rejectedId = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Rejected, Base, Base);
            var pendingId = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Pending, Base.AddDays(1), Base.AddDays(1));

            var (rejectedSection, _) = await FindAsync(client, actors.PlayerToken, rejectedId);
            var (pendingSection, _) = await FindAsync(client, actors.PlayerToken, pendingId);

            Assert.Null(rejectedSection);
            Assert.Equal("Pending", pendingSection);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Several_terminal_rows_show_only_the_most_recently_updated()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "pf-latest");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var oldest = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Rejected, Base, Base.AddMinutes(1));
            var newest = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Removed, Base, Base.AddMinutes(5));
            var middle = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Cancelled, Base, Base.AddMinutes(3));

            var cancelled = await ListSectionAsync(client, actors.PlayerToken, "Cancelled");

            var item = Assert.Single(cancelled);
            Assert.Equal(newest, item.ReservationId);
            Assert.Equal("Removed", item.Reason);
            Assert.DoesNotContain(oldest, cancelled.Select(i => i.ReservationId));
            Assert.DoesNotContain(middle, cancelled.Select(i => i.ReservationId));
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Equal_updated_at_breaks_tie_by_greater_reservation_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "pf-tie");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            var first = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Rejected, Base, Base);
            var second = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Cancelled, Base, Base);

            var cancelled = await ListSectionAsync(client, actors.PlayerToken, "Cancelled");

            // Desempate por Id (Guid.CompareTo, mesma comparação do código em memória): fica o maior.
            var expected = new[] { first, second }.Max();
            var item = Assert.Single(cancelled);
            Assert.Equal(expected, item.ReservationId);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- ordem ----------

    [Fact]
    public async Task Confirmed_and_pending_are_ordered_by_startsAt_ascending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "order-asc");

        try
        {
            var late = Future().AddDays(10);
            var early = Future().AddDays(2);
            var mid = Future().AddDays(5);

            var confirmedIds = new List<Guid>();
            var pendingIds = new List<Guid>();
            foreach (var start in new[] { late, early, mid })
            {
                var c = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
                confirmedIds.Add(await InsertReservationAsync(factory, c.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base));
                var p = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
                pendingIds.Add(await InsertReservationAsync(factory, p.OccurrenceId, actors.PlayerId, MatchReservationStatus.Pending, Base, Base));
            }

            var confirmed = await ListSectionAsync(client, actors.PlayerToken, "Confirmed");
            var pending = await ListSectionAsync(client, actors.PlayerToken, "Pending");

            Assert.Equal(new[] { early, mid, late }, confirmed.Select(i => i.StartsAt).ToArray());
            Assert.Equal(new[] { early, mid, late }, pending.Select(i => i.StartsAt).ToArray());
            Assert.Equal(confirmedIds[1], confirmed[0].ReservationId);
            Assert.Equal(pendingIds[1], pending[0].ReservationId);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task History_and_cancelled_are_ordered_by_startsAt_descending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "order-desc");

        try
        {
            // History: Confirmed passadas em três datas.
            var historyStarts = new[] { Past().AddDays(-8), Past().AddDays(-1), Past().AddDays(-4) };
            foreach (var start in historyStarts)
            {
                var h = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
                await InsertReservationAsync(factory, h.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);
            }

            // Cancelled: rejeitadas em ocorrências com StartsAt futuro (todas > now); ordenação por StartsAt, não por UpdatedAt.
            var cancelledStarts = new[] { Future().AddDays(3), Future().AddDays(-1), Future().AddDays(-7) };
            foreach (var start in cancelledStarts)
            {
                var c = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
                await InsertReservationAsync(factory, c.OccurrenceId, actors.PlayerId, MatchReservationStatus.Rejected, Base, Base);
            }

            var history = await ListSectionAsync(client, actors.PlayerToken, "History");
            var cancelled = await ListSectionAsync(client, actors.PlayerToken, "Cancelled");

            Assert.Equal(historyStarts.OrderByDescending(s => s).ToArray(), history.Select(i => i.StartsAt).ToArray());
            Assert.Equal(cancelledStarts.OrderByDescending(s => s).ToArray(), cancelled.Select(i => i.StartsAt).ToArray());
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Same_startsAt_breaks_tie_by_reservation_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "order-tie");

        try
        {
            var start = Future().AddDays(4);
            var a = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
            var b = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: start);
            var idA = await InsertReservationAsync(factory, a.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);
            var idB = await InsertReservationAsync(factory, b.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            var confirmed = await ListSectionAsync(client, actors.PlayerToken, "Confirmed");

            Assert.Equal(new[] { idA, idB }.OrderBy(id => id).ToArray(), confirmed.Select(i => i.ReservationId).ToArray());
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- paginação ----------

    [Fact]
    public async Task Pagination_walks_all_items_with_has_next_page()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "paging");

        try
        {
            var ids = new List<Guid>();
            for (var i = 0; i < 3; i++)
            {
                var f = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future().AddDays(i + 1));
                ids.Add(await InsertReservationAsync(factory, f.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base));
            }

            var (s1, raw1) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&page=1&pageSize=2");
            var (s2, raw2) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&page=2&pageSize=2");
            var (s3, raw3) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&page=3&pageSize=2");

            Assert.Equal(HttpStatusCode.OK, s1);
            Assert.Equal(HttpStatusCode.OK, s2);
            Assert.Equal(HttpStatusCode.OK, s3);

            Assert.Equal((1, 2, true), ListReservationsTestSupport.ParsePaging(raw1));
            Assert.Equal((2, 2, false), ListReservationsTestSupport.ParsePaging(raw2));
            Assert.Equal((3, 2, false), ListReservationsTestSupport.ParsePaging(raw3));

            var page1 = ParseItems(raw1).Select(i => i.ReservationId).ToList();
            var page2 = ParseItems(raw2).Select(i => i.ReservationId).ToList();
            Assert.Empty(ParseItems(raw3));
            Assert.Equal(2, page1.Count);
            Assert.Single(page2);
            Assert.Empty(page1.Intersect(page2));
            Assert.Equal(ids.OrderBy(id => id).ToArray(), page1.Concat(page2).OrderBy(id => id).ToArray());
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Page_and_pageSize_are_normalized()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "normalize");

        try
        {
            var f = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            await InsertReservationAsync(factory, f.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            var (_, noParams) = await GetAsync(client, actors.PlayerToken, "section=Confirmed");
            Assert.Equal((1, 20, false), ListReservationsTestSupport.ParsePaging(noParams));

            var (_, big) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&pageSize=60");
            Assert.Equal((1, 50, false), ListReservationsTestSupport.ParsePaging(big));

            var (_, zero) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&pageSize=0");
            Assert.Equal(20, ListReservationsTestSupport.ParsePaging(zero).PageSize);

            var (_, junk) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&pageSize=abc&page=abc");
            Assert.Equal((1, 20, false), ListReservationsTestSupport.ParsePaging(junk));

            var (_, negative) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&page=-5");
            Assert.Equal(1, ListReservationsTestSupport.ParsePaging(negative).Page);

            var (statusFar, far) = await GetAsync(client, actors.PlayerToken, "section=Confirmed&page=99999&pageSize=2");
            Assert.Equal(HttpStatusCode.OK, statusFar);
            Assert.Equal((10_000, 2, false), ListReservationsTestSupport.ParsePaging(far));
            Assert.Empty(ParseItems(far));
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Empty_section_returns_200_with_no_items()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "empty");

        try
        {
            foreach (var section in AllSections)
            {
                var (status, raw) = await GetAsync(client, actors.PlayerToken, $"section={section}");

                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Empty(ParseItems(raw));
                Assert.Equal((1, 20, false), ListReservationsTestSupport.ParsePaging(raw));
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- campos e contrato ----------

    [Fact]
    public async Task Item_fields_follow_occurrence_counts_organizer_flag_and_reason_rules()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "fields");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            await SetConfirmedCountAsync(factory, fixture.OccurrenceId, 3);
            var playerReservationId = await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            var playerItem = Assert.Single(await ListSectionAsync(client, actors.PlayerToken, "Confirmed"));
            Assert.Equal(playerReservationId, playerItem.ReservationId);
            Assert.Equal(fixture.MatchId, playerItem.MatchId);
            Assert.Equal(fixture.OccurrenceId, playerItem.OccurrenceId);
            Assert.Equal(4, playerItem.TotalCapacity);
            Assert.Equal(3, playerItem.ConfirmedCount);
            Assert.Equal(playerItem.TotalCapacity - playerItem.ConfirmedCount, playerItem.AvailableSlots);
            Assert.False(playerItem.IsOrganizer);
            Assert.Null(playerItem.Reason);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // P-6 da 0013: reservas do organizador nas próprias ocorrências são ocultadas em /me/reservations
    // (ficam em /me/matches). Antes da 0013 este teste esperava o item com isOrganizer=true.
    [Fact]
    public async Task Organizer_own_match_reservation_is_hidden_from_every_section_p6()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "organizer");

        try
        {
            // Partida do organizador: a reserva Confirmed dele é criada pelo fixture.
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());

            foreach (var section in AllSections)
            {
                var items = await ListSectionAsync(client, actors.OrganizerToken, section);
                Assert.DoesNotContain(items, i => i.OccurrenceId == fixture.OccurrenceId);
            }

            var (status, raw) = await GetAsync(client, actors.OrganizerToken, "section=Confirmed&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Empty(ParseItems(raw));
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    [Fact]
    public async Task Raw_json_has_exact_item_keys_and_no_third_party_or_address_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "rawjson");

        try
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future());
            await InsertReservationAsync(factory, fixture.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            // Ocorrência separada para que a linha Cancelled não seja escondida pela reserva ativa (P-F).
            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: Future().AddDays(1));
            await InsertReservationAsync(factory, other.OccurrenceId, actors.PlayerId, MatchReservationStatus.Rejected, Base, Base.AddMinutes(1));

            var (status, raw) = await GetAsync(client, actors.PlayerToken, "section=Confirmed");
            var (_, cancelledRaw) = await GetAsync(client, actors.PlayerToken, "section=Cancelled");

            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;
            Assert.Equal(
                new[] { "hasNextPage", "items", "page", "pageSize" },
                root.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

            var first = root.GetProperty("items")[0];
            Assert.Equal(
                ItemKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                first.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray());

            foreach (var forbidden in new[]
            {
                "organizerId", "userId", "street", "zipCode", "latitude", "longitude",
                "neighborhood", "displayName", "addressStreet", "addressZipCode",
            })
            {
                Assert.DoesNotContain($"\"{forbidden}\"", raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain($"\"{forbidden}\"", cancelledRaw, StringComparison.OrdinalIgnoreCase);
            }

            // Valores de endereço e de identidade de terceiros não podem vazar em nenhum formato.
            Assert.DoesNotContain("Rua Augusta", raw);
            Assert.DoesNotContain("01305000", raw);
            Assert.DoesNotContain("Consola", raw);
            Assert.DoesNotContain(actors.OrganizerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(actors.PlayerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(actors.OrganizerId.ToString(), cancelledRaw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(actors.PlayerId.ToString(), cancelledRaw, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- fronteira StartsAt == now (relógio fixo) ----------

    [Fact]
    public async Task Start_equal_to_now_is_not_open_and_one_millisecond_later_is_open()
    {
        var now = new DateTimeOffset(DateTime.UtcNow.Date.AddHours(20), TimeSpan.Zero);
        await using var factory = new MatchTestFactory(timeProvider: new FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var actors = await CreateActorsAsync(factory, client, "boundary");

        try
        {
            // Confirmed com StartsAt == now: não está aberta, vai para History.
            var confirmedAtNow = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now);
            var confirmedAtNowId = await InsertReservationAsync(factory, confirmedAtNow.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            // Pending com StartsAt == now: Cancelled com motivo Expired.
            var pendingAtNow = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now);
            var pendingAtNowId = await InsertReservationAsync(factory, pendingAtNow.OccurrenceId, actors.PlayerId, MatchReservationStatus.Pending, Base, Base);

            // Um milissegundo depois de now: ainda aberta (Pending e Confirmed).
            var pendingAfter = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now.AddMilliseconds(1));
            var pendingAfterId = await InsertReservationAsync(factory, pendingAfter.OccurrenceId, actors.PlayerId, MatchReservationStatus.Pending, Base, Base);
            var confirmedAfter = await ReservationTestSupport.InsertOccurrenceAsync(factory, actors.OrganizerId, totalCapacity: 4, startsAt: now.AddMilliseconds(1));
            var confirmedAfterId = await InsertReservationAsync(factory, confirmedAfter.OccurrenceId, actors.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            var confirmedAtNowResult = await FindAsync(client, actors.PlayerToken, confirmedAtNowId);
            Assert.Equal("History", confirmedAtNowResult.Section);

            var pendingAtNowResult = await FindAsync(client, actors.PlayerToken, pendingAtNowId);
            Assert.Equal("Cancelled", pendingAtNowResult.Section);
            Assert.Equal("Expired", pendingAtNowResult.View?.Reason);

            var pendingAfterResult = await FindAsync(client, actors.PlayerToken, pendingAfterId);
            Assert.Equal("Pending", pendingAfterResult.Section);

            var confirmedAfterResult = await FindAsync(client, actors.PlayerToken, confirmedAfterId);
            Assert.Equal("Confirmed", confirmedAfterResult.Section);
        }
        finally
        {
            await CleanupActorsAsync(factory, actors);
        }
    }

    // ---------- isolamento ----------

    [Fact]
    public async Task Users_never_see_each_others_reservations()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var a = await CreateActorsAsync(factory, client, "iso-a");
        var b = await CreateActorsAsync(factory, client, "iso-b");

        try
        {
            // Partida de A; B tem reserva Confirmed nela. A também tem a própria partida em Confirmed (organizador).
            var fixtureA = await ReservationTestSupport.InsertOccurrenceAsync(factory, a.OrganizerId, totalCapacity: 4, startsAt: Future());
            var bReservationId = await InsertReservationAsync(factory, fixtureA.OccurrenceId, b.PlayerId, MatchReservationStatus.Confirmed, Base, Base);

            // Reserva de A (jogador) na partida de B, em Pending: aparece só na lista de A, nunca na de B.
            var fixtureB = await ReservationTestSupport.InsertOccurrenceAsync(factory, b.OrganizerId, totalCapacity: 4, startsAt: Future());
            var aPendingInBId = await InsertReservationAsync(factory, fixtureB.OccurrenceId, a.PlayerId, MatchReservationStatus.Pending, Base, Base);

            var aConfirmed = await ListSectionAsync(client, a.OrganizerToken, "Confirmed");
            // A como jogador: a reserva Pending na partida de B é dele, então vem pelo token de jogador.
            var aPending = await ListSectionAsync(client, a.PlayerToken, "Pending");
            var bConfirmed = await ListSectionAsync(client, b.PlayerToken, "Confirmed");
            var bPending = await ListSectionAsync(client, b.PlayerToken, "Pending");

            // A: a própria reserva de organizador na partida de A fica oculta em /me/reservations
            // (P-6 da 0013: reservas do organizador nas próprias ocorrências); nada de B.
            Assert.DoesNotContain(fixtureA.OccurrenceId, aConfirmed.Select(i => i.OccurrenceId));
            Assert.Empty(aConfirmed);
            Assert.DoesNotContain(bReservationId, aConfirmed.Select(i => i.ReservationId));
            Assert.DoesNotContain(bReservationId, aPending.Select(i => i.ReservationId));
            Assert.Equal(new[] { aPendingInBId }, aPending.Select(i => i.ReservationId).ToArray());

            // B: só a própria reserva; a de A na partida de B aparece só para A.
            var bItem = Assert.Single(bConfirmed);
            Assert.Equal(bReservationId, bItem.ReservationId);
            Assert.False(bItem.IsOrganizer);
            Assert.Equal(fixtureA.OccurrenceId, bItem.OccurrenceId);
            Assert.Empty(bPending);
            Assert.DoesNotContain(aPendingInBId, bPending.Select(i => i.ReservationId));

            // A reserva Pending de a.Player (partida de b) não aparece para os organizadores b e a, em nenhuma das 4 seções.
            foreach (var token in new[] { b.OrganizerToken, a.OrganizerToken })
            {
                foreach (var section in AllSections)
                {
                    var items = await ListSectionAsync(client, token, section);
                    Assert.DoesNotContain(aPendingInBId, items.Select(i => i.ReservationId));
                }
            }
        }
        finally
        {
            await CleanupActorsAsync(factory, a);
            await CleanupActorsAsync(factory, b);
        }
    }
}
