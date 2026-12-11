using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.WaitlistTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>Suporte da lista de espera (spec 0017): rotas, leituras e datas de nascimento.</summary>
internal static class WaitlistTestSupport
{
    internal const string AlreadyWaitlistedProblemType = "https://fecha11.app/errors/already-waitlisted";
    internal const string SeatsAvailableProblemType = "https://fecha11.app/errors/seats-available";
    internal const string NotWaitlistedProblemType = "https://fecha11.app/errors/reservation-not-waitlisted";
    internal const string NotOwnerProblemType = "https://fecha11.app/errors/not-reservation-owner";
    internal const string NotActiveProblemType = "https://fecha11.app/errors/reservation-not-active";
    internal const string NotConfirmedProblemType = "https://fecha11.app/errors/reservation-not-confirmed";
    internal const string UnverifiedProblemType = "https://fecha11.app/errors/email-not-verified";

    /// <summary>Data de nascimento dentro da faixa 18–45 dos testes (idade ~30 na data da partida).</summary>
    internal static readonly DateOnly EligibleBirthDate = new(1996, 6, 15);

    /// <summary>Data de nascimento fora da faixa 18–45 (idade ~10).</summary>
    internal static readonly DateOnly TooYoungBirthDate = new(2016, 6, 15);

    internal const int AgeMin = 18;
    internal const int AgeMax = 45;

    internal static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static Task<HttpResponseMessage> JoinAsync(HttpClient client, Guid matchId, Guid occurrenceId, string? token) =>
        PostAsync(client, ReservationsPath(matchId, occurrenceId) + "/waitlist", token);

    internal static Task<HttpResponseMessage> InviteAsync(HttpClient client, Guid matchId, Guid occurrenceId, Guid reservationId, string? token) =>
        PostAsync(client, ReservationsPath(matchId, occurrenceId) + $"/waitlist/{reservationId}/invite", token);

    internal static Task<HttpResponseMessage> LeaveAsync(HttpClient client, Guid matchId, Guid occurrenceId, Guid reservationId, string? token) =>
        PostAsync(client, ReservationsPath(matchId, occurrenceId) + $"/waitlist/{reservationId}/leave", token);

    internal static async Task<JsonDocument> ReadDetailsAsync(HttpClient client, string token, Guid matchId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/matches/{matchId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    /// <summary>Fila (<c>status=Waitlisted</c>) vista pelo organizador, na ordem devolvida pela API.</summary>
    internal static async Task<List<ListReservationsTestSupport.ListItem>> ListWaitlistAsync(
        HttpClient client,
        Guid matchId,
        Guid occurrenceId,
        string token)
    {
        var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, matchId, occurrenceId, "status=Waitlisted&pageSize=50", token);
        Assert.Equal(HttpStatusCode.OK, status);
        return ListReservationsTestSupport.ParseItems(raw);
    }

    /// <summary>Ids das reservas de uma seção de <c>GET /api/v1/me/reservations</c>.</summary>
    internal static async Task<List<Guid>> MySectionIdsAsync(HttpClient client, string token, string section)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/me/reservations?section={section}&pageSize=50");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("reservationId").GetGuid())
            .ToList();
    }

    /// <summary>Entrada na fila gravada direto no banco (estado de fixture; não passa pela trava).</summary>
    internal static Task<Guid> AddWaitlistedAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, Guid userId) =>
        AddReviewReservationAsync(factory, occurrenceId, userId, MatchReservationStatus.Waitlisted);

    internal static async Task<int> ConfirmedCountAsync(WebApplicationFactory<Program> factory, Guid occurrenceId) =>
        (await ReadStateAsync(factory, occurrenceId)).ConfirmedCount;

    /// <summary>Ocorrência com um assento livre (organizador + 1 vaga) e ocorrência lotada (capacidade 1, só o organizador).</summary>
    internal static Task<Fixture> FullAsync(WebApplicationFactory<Program> factory, Guid organizerId, MatchApprovalMode mode, int? minAge = null, int? maxAge = null) =>
        InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: mode, minAge: minAge, maxAge: maxAge);

    internal static Task<Fixture> WithFreeSeatAsync(WebApplicationFactory<Program> factory, Guid organizerId, MatchApprovalMode mode, int? minAge = null, int? maxAge = null) =>
        InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: mode, minAge: minAge, maxAge: maxAge);
}

/// <summary>
/// Integração HTTP da lista de espera (spec 0017) contra Postgres real: entrar,
/// listar (FIFO), convidar, sair, ordem das checagens, leituras e convivência
/// com a solicitação de reserva. Cada teste confere linhas e <c>ConfirmedCount</c>.
/// </summary>
public sealed class WaitlistTests
{
    // ---------------------------------------------------------------------
    // Entrar na fila
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Join_on_full_automatic_returns_201_waitlisted_and_does_not_touch_confirmed_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-auto-org");
        var userEmail = UniqueEmail("wl-auto-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Automatic);

            using var response = await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken);
            var outcome = await ReadOutcomeAsync(response);

            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Waitlisted", outcome.ReservationStatus);
            Assert.NotNull(outcome.ReservationId);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Join_on_full_manual_returns_201_waitlisted_and_does_not_touch_confirmed_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-manual-org");
        var userEmail = UniqueEmail("wl-manual-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Waitlisted", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Fila FIFO, leitura do organizador e paginação
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Waitlist_is_listed_fifo_for_the_organizer_without_user_id_or_pii()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-fifo-org");
        var emails = new[] { UniqueEmail("wl-fifo-a"), UniqueEmail("wl-fifo-b"), UniqueEmail("wl-fifo-c") };

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var users = new List<(Guid Id, string Token, string Email)>();
            foreach (var email in emails)
            {
                var (id, token) = await CreateVerifiedUserAsync(factory, client, email);
                users.Add((id, token, email));
            }

            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joinedIds = new List<Guid>();
            foreach (var user in users)
            {
                var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, user.Token));
                Assert.Equal(HttpStatusCode.Created, outcome.Status);
                joinedIds.Add(outcome.ReservationId!.Value);
            }

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Waitlisted", organizerToken);
            Assert.Equal(HttpStatusCode.OK, status);

            var items = ListReservationsTestSupport.ParseItems(raw);
            Assert.Equal(joinedIds, items.Select(item => item.ReservationId).ToList());
            Assert.All(items, item =>
            {
                Assert.Equal("Waitlisted", item.Status);
                Assert.False(item.IsOrganizer);
                Assert.False(string.IsNullOrWhiteSpace(item.DisplayName));
                Assert.DoesNotContain("@", item.DisplayName);
            });

            // Sem userId, e-mail nem id de usuário no JSON bruto.
            Assert.DoesNotContain("userId", raw, StringComparison.OrdinalIgnoreCase);
            foreach (var user in users)
            {
                Assert.DoesNotContain(user.Email, raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(user.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            foreach (var email in emails)
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Waitlist_pagination_returns_pages_in_fifo_order_with_has_next_page()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-page-org");
        var emails = new[] { UniqueEmail("wl-page-a"), UniqueEmail("wl-page-b"), UniqueEmail("wl-page-c") };

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joinedIds = new List<Guid>();
            foreach (var email in emails)
            {
                var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
                joinedIds.Add((await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, token))).ReservationId!.Value);
            }

            var (s1, raw1) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Waitlisted&page=1&pageSize=2", organizerToken);
            var (s2, raw2) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Waitlisted&page=2&pageSize=2", organizerToken);

            Assert.Equal(HttpStatusCode.OK, s1);
            Assert.Equal(HttpStatusCode.OK, s2);
            Assert.Equal(joinedIds.Take(2).ToList(), ListReservationsTestSupport.ParseItems(raw1).Select(i => i.ReservationId).ToList());
            Assert.Equal(joinedIds.Skip(2).ToList(), ListReservationsTestSupport.ParseItems(raw2).Select(i => i.ReservationId).ToList());
            Assert.True(HasNextPage(raw1));
            Assert.False(HasNextPage(raw2));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            foreach (var email in emails)
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Empty_waitlist_lists_no_items_for_the_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-empty-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var items = await WaitlistTestSupport.ListWaitlistAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken);
            Assert.Empty(items);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Listing_waitlist_as_non_organizer_returns_403_and_invalid_status_returns_400_listing_the_three_values()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-list-org");
        var playerEmail = UniqueEmail("wl-list-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var (forbidden, forbiddenRaw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Waitlisted", playerToken);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden);
            Assert.Equal(ListReservationsTestSupport.NotOrganizerType, ListReservationsTestSupport.ProblemTypeOf(forbiddenRaw));

            var (badRequest, badRaw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Rejected", organizerToken);
            Assert.Equal(HttpStatusCode.BadRequest, badRequest);
            Assert.Contains("Pending", badRaw);
            Assert.Contains("Confirmed", badRaw);
            Assert.Contains("Waitlisted", badRaw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Ordem das checagens ao entrar (A8)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Join_with_match_or_occurrence_of_another_match_returns_404_match_not_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-404-org");
        var userEmail = UniqueEmail("wl-404-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var first = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var second = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var unknownMatch = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, Guid.NewGuid(), first.OccurrenceId, userToken));
            Assert.Equal(HttpStatusCode.NotFound, unknownMatch.Status);
            Assert.Equal(MatchNotFoundType, unknownMatch.ProblemType);

            var crossMatch = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, first.MatchId, second.OccurrenceId, userToken));
            Assert.Equal(HttpStatusCode.NotFound, crossMatch.Status);
            Assert.Equal(MatchNotFoundType, crossMatch.ProblemType);

            var state = await AssertInvariantAsync(factory, first.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, first.OccurrenceId, await ReadUserIdAsync(factory, userEmail)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Theory]
    [InlineData("occurrence-cancelled")]
    [InlineData("match-cancelled")]
    [InlineData("occurrence-past")]
    public async Task Join_on_closed_occurrence_returns_409_occurrence_closed_even_when_full(string scenario)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail($"wl-closed-{scenario}-org");
        var userEmail = UniqueEmail($"wl-closed-{scenario}-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 1,
                approvalMode: MatchApprovalMode.Manual,
                matchStatus: scenario == "match-cancelled" ? MatchStatus.Cancelled : MatchStatus.Active,
                occurrenceStatus: scenario == "occurrence-cancelled" ? MatchOccurrenceStatus.Cancelled : MatchOccurrenceStatus.Active,
                startsAt: scenario == "occurrence-past" ? DateTimeOffset.UtcNow.AddDays(-1) : null);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Join_by_user_with_pending_or_confirmed_reservation_returns_already_reserved_even_with_free_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-reserved-org");
        var pendingEmail = UniqueEmail("wl-reserved-pending");
        var confirmedEmail = UniqueEmail("wl-reserved-confirmed");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (pendingId, pendingToken) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var (confirmedId, confirmedToken) = await CreateVerifiedUserAsync(factory, client, confirmedEmail);

            // Lotada e manual: Pending já existente.
            var full = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            await AddReviewReservationAsync(factory, full.OccurrenceId, pendingId, MatchReservationStatus.Pending);
            var pendingOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, full.MatchId, full.OccurrenceId, pendingToken));
            Assert.Equal(AlreadyReservedType, pendingOutcome.ProblemType);

            // Com vaga livre: Confirmed recebe already-reserved, não seats-available.
            var withSeat = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Manual);
            await AddReviewReservationAsync(factory, withSeat.OccurrenceId, confirmedId, MatchReservationStatus.Confirmed);
            var confirmedOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, withSeat.MatchId, withSeat.OccurrenceId, confirmedToken));
            Assert.Equal(HttpStatusCode.Conflict, confirmedOutcome.Status);
            Assert.Equal(AlreadyReservedType, confirmedOutcome.ProblemType);

            // Organizador (Confirmed) na própria partida lotada.
            var organizerOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, full.MatchId, full.OccurrenceId, organizerToken));
            Assert.Equal(AlreadyReservedType, organizerOutcome.ProblemType);

            var state = await AssertInvariantAsync(factory, withSeat.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, withSeat.OccurrenceId, confirmedId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, pendingEmail);
            await CleanupAsync(factory, confirmedEmail);
        }
    }

    [Fact]
    public async Task Join_twice_returns_already_waitlisted_and_keeps_a_single_row()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-twice-org");
        var userEmail = UniqueEmail("wl-twice-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var first = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            var second = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Created, first.Status);
            Assert.Equal(HttpStatusCode.Conflict, second.Status);
            Assert.Equal(AlreadyWaitlistedProblemType, second.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Waitlisted_user_joining_with_free_seat_gets_already_waitlisted_before_seats_available()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-order-org");
        var userEmail = UniqueEmail("wl-order-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Manual);
            await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, userId);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(AlreadyWaitlistedProblemType, outcome.ProblemType);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Join_without_birth_date_on_age_restricted_match_returns_422_birth_date_required_even_with_free_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-bd-org");
        var fullEmail = UniqueEmail("wl-bd-full");
        var freeEmail = UniqueEmail("wl-bd-free");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userFullId, userFullToken) = await CreateVerifiedUserAsync(factory, client, fullEmail);
            var (_, userFreeToken) = await CreateVerifiedUserAsync(factory, client, freeEmail);

            var full = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual, AgeMin, AgeMax);
            var fullOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, full.MatchId, full.OccurrenceId, userFullToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, fullOutcome.Status);
            Assert.Equal(BirthDateRequiredType, fullOutcome.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, full.OccurrenceId, userFullId));

            var free = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Manual, AgeMin, AgeMax);
            var freeOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, free.MatchId, free.OccurrenceId, userFreeToken));
            Assert.Equal(BirthDateRequiredType, freeOutcome.ProblemType);
            Assert.Equal(1, (await AssertInvariantAsync(factory, free.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, fullEmail);
            await CleanupAsync(factory, freeEmail);
        }
    }

    [Fact]
    public async Task Join_outside_age_range_returns_422_age_not_allowed_and_eligible_user_joins_with_201()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-age-org");
        var youngEmail = UniqueEmail("wl-age-young");
        var okEmail = UniqueEmail("wl-age-ok");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (youngId, youngToken) = await CreateVerifiedUserAsync(factory, client, youngEmail);
            var (okId, okToken) = await CreateVerifiedUserAsync(factory, client, okEmail);
            await SetBirthDateAsync(factory, youngId, TooYoungBirthDate);
            await SetBirthDateAsync(factory, okId, EligibleBirthDate);

            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual, AgeMin, AgeMax);

            var young = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, youngToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, young.Status);
            Assert.Equal(AgeNotAllowedType, young.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, youngId));

            var ok = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, okToken));
            Assert.Equal(HttpStatusCode.Created, ok.Status);
            Assert.Equal("Waitlisted", ok.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, okId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, youngEmail);
            await CleanupAsync(factory, okEmail);
        }
    }

    [Fact]
    public async Task Join_with_free_seat_returns_409_seats_available_and_creates_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-seats-org");
        var userEmail = UniqueEmail("wl-seats-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(SeatsAvailableProblemType, outcome.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Join_without_token_returns_401_and_unverified_user_returns_403_persisting_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-auth-org");
        var unverifiedEmail = UniqueEmail("wl-auth-unverified");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            using var anonymous = await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var token = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, token));
            Assert.Equal(HttpStatusCode.Forbidden, outcome.Status);
            Assert.Equal(WaitlistTestSupport.UnverifiedProblemType, outcome.ProblemType);

            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, unverifiedId));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Convivência com a solicitação de reserva (R7 e regras 0010 preservadas)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Request_by_waitlisted_user_returns_already_waitlisted_and_keeps_the_row()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-req-wl-org");
        var userEmail = UniqueEmail("wl-req-wl-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Automatic);
            await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, userId);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(AlreadyWaitlistedProblemType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Request_on_full_automatic_still_returns_occurrence_full_and_creates_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-req-full-org");
        var userEmail = UniqueEmail("wl-req-full-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceFullType, outcome.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Request_on_full_manual_still_creates_pending_without_consuming_a_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-req-man-org");
        var userEmail = UniqueEmail("wl-req-man-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Pending", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Pending, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Detalhes da partida (A3)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Match_details_expose_waitlisted_status_and_id_without_address_and_without_last_outcome()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-det-org");
        var userEmail = UniqueEmail("wl-det-user");
        var confirmedEmail = UniqueEmail("wl-det-confirmed");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var (confirmedId, confirmedToken) = await CreateVerifiedUserAsync(factory, client, confirmedEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            using var waitlistedJson = await WaitlistTestSupport.ReadDetailsAsync(client, userToken, fixture.MatchId);
            var waitlisted = waitlistedJson.RootElement;
            Assert.Equal("Waitlisted", waitlisted.GetProperty("myReservationStatus").GetString());
            Assert.Equal(joined.ReservationId, waitlisted.GetProperty("myReservationId").GetGuid());
            Assert.Equal(JsonValueKind.Null, waitlisted.GetProperty("myLastOutcome").ValueKind);
            Assert.Equal(JsonValueKind.Null, waitlisted.GetProperty("address").ValueKind);
            Assert.False(waitlisted.GetProperty("isOrganizer").GetBoolean());

            using var organizerJson = await WaitlistTestSupport.ReadDetailsAsync(client, organizerToken, fixture.MatchId);
            Assert.True(organizerJson.RootElement.GetProperty("isOrganizer").GetBoolean());
            Assert.NotEqual(JsonValueKind.Null, organizerJson.RootElement.GetProperty("address").ValueKind);

            // Confirmed continua com endereço (regressão): reserva confirmada com vaga livre.
            var withSeat = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Manual);
            await AddReviewReservationAsync(factory, withSeat.OccurrenceId, confirmedId, MatchReservationStatus.Confirmed);
            using var confirmedJson = await WaitlistTestSupport.ReadDetailsAsync(client, confirmedToken, withSeat.MatchId);
            Assert.Equal("Confirmed", confirmedJson.RootElement.GetProperty("myReservationStatus").GetString());
            Assert.NotEqual(JsonValueKind.Null, confirmedJson.RootElement.GetProperty("address").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
            await CleanupAsync(factory, confirmedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Convidar (R4/R5)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Invite_with_free_seat_confirms_consumes_one_seat_and_shows_in_my_confirmed_section()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-ok-org");
        var userEmail = UniqueEmail("wl-inv-ok-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);

            Assert.Contains(joined.ReservationId.Value, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Confirmed"));
            Assert.Empty(await WaitlistTestSupport.ListWaitlistAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_without_free_seat_returns_409_occurrence_full_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-full-org");
        var userEmail = UniqueEmail("wl-inv-full-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceFullType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_can_pick_the_second_in_line_and_the_rest_keep_their_order()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-2nd-org");
        var emails = new[] { UniqueEmail("wl-inv-2nd-a"), UniqueEmail("wl-inv-2nd-b"), UniqueEmail("wl-inv-2nd-c") };

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var queue = new List<(Guid ReservationId, Guid UserId, string Token)>();
            foreach (var email in emails)
            {
                var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
                var joinOutcome = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, token));
                queue.Add((joinOutcome.ReservationId!.Value, userId, token));
            }

            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);
            var second = queue[1];

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, second.ReservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);

            var remaining = await WaitlistTestSupport.ListWaitlistAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken);
            Assert.Equal(new[] { queue[0].ReservationId, queue[2].ReservationId }, remaining.Select(item => item.ReservationId).ToArray());
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, second.UserId)));
            // Organizador liberou a vaga dele (count 0); o convidado ocupa a única vaga.
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            foreach (var email in emails)
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Invite_by_non_organizer_returns_403_not_organizer_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-403-org");
        var userEmail = UniqueEmail("wl-inv-403-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, userToken));

            Assert.Equal(HttpStatusCode.Forbidden, outcome.Status);
            Assert.Equal(NotOrganizerType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(0, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_unknown_reservation_or_from_another_occurrence_returns_404_reservation_not_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-404-org");
        var userEmail = UniqueEmail("wl-inv-404-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var other = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joinedOther = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, other.MatchId, other.OccurrenceId, userToken));

            var unknown = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, Guid.NewGuid(), organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
            Assert.Equal(ReservationNotFoundType, unknown.ProblemType);

            var crossOccurrence = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joinedOther.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, crossOccurrence.Status);
            Assert.Equal(ReservationNotFoundType, crossOccurrence.ProblemType);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_of_non_waitlisted_reservation_returns_409_reservation_not_waitlisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-nw-org");
        var pendingEmail = UniqueEmail("wl-inv-nw-pending");
        var confirmedEmail = UniqueEmail("wl-inv-nw-confirmed");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var (confirmedId, _) = await CreateVerifiedUserAsync(factory, client, confirmedEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var pendingReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);
            var confirmedReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, confirmedId, MatchReservationStatus.Confirmed);

            var pending = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, pendingReservation, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, pending.Status);
            Assert.Equal(NotWaitlistedProblemType, pending.ProblemType);

            var confirmed = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, confirmedReservation, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, confirmed.Status);
            Assert.Equal(NotWaitlistedProblemType, confirmed.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, pendingReservation)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, pendingEmail);
            await CleanupAsync(factory, confirmedEmail);
        }
    }

    [Fact]
    public async Task Invite_when_invitee_became_too_young_returns_422_keeps_waitlisted_and_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-422-org");
        var userEmail = UniqueEmail("wl-inv-422-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            await SetBirthDateAsync(factory, userId, EligibleBirthDate);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual, AgeMin, AgeMax);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            Assert.Equal(HttpStatusCode.Created, joined.Status);
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);

            // Depois de entrar, a data de nascimento passa a ficar fora da faixa.
            await SetBirthDateAsync(factory, userId, TooYoungBirthDate);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));

            Assert.Equal(HttpStatusCode.UnprocessableEntity, outcome.Status);
            Assert.Equal(AgeNotAllowedType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(0, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_when_birth_date_was_removed_returns_422_birth_date_required()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-bd-org");
        var userEmail = UniqueEmail("wl-inv-bd-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            await SetBirthDateAsync(factory, userId, EligibleBirthDate);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual, AgeMin, AgeMax);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);
            await SetBirthDateAsync(factory, userId, null);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));

            Assert.Equal(HttpStatusCode.UnprocessableEntity, outcome.Status);
            Assert.Equal(BirthDateRequiredType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Invite_on_closed_occurrence_returns_409_occurrence_closed_and_keeps_waitlisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-inv-closed-org");
        var userEmail = UniqueEmail("wl-inv-closed-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 3,
                approvalMode: MatchApprovalMode.Manual,
                occurrenceStatus: MatchOccurrenceStatus.Cancelled);
            var waitlisted = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, userId);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlisted, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, (await ReadRowAsync(factory, waitlisted)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Sair da fila (R6, A4, A7)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Approve_reject_and_remove_on_waitlisted_reservation_return_409_and_keep_status_and_seats()
    {
        // Espera não é Pending nem Confirmed: aprovar/rejeitar (reservation-not-pending)
        // e remover (reservation-not-confirmed) devem falhar mesmo com vagas livres.
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-rev-org");
        var userEmail = UniqueEmail("wl-rev-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, userEmail);
            // Capacidade 3 com o organizador: duas vagas livres.
            var fixture = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Manual);
            var reservationId = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, userId);
            var before = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, before.TotalCapacity - before.ConfirmedCount);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            var remove = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(ReservationNotPendingType, approve.ProblemType);
            Assert.Equal(HttpStatusCode.Conflict, reject.Status);
            Assert.Equal(ReservationNotPendingType, reject.ProblemType);
            Assert.Equal(HttpStatusCode.Conflict, remove.Status);
            Assert.Equal(NotConfirmedProblemType, remove.ProblemType);

            Assert.Equal(MatchReservationStatus.Waitlisted, (await ReadRowAsync(factory, reservationId)).Status);
            var after = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(before.ConfirmedCount, after.ConfirmedCount);
            Assert.Equal(1, after.ConfirmedCount);
            Assert.Equal(2, after.TotalCapacity - after.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Leave_removes_from_queue_keeps_confirmed_count_and_shows_in_my_cancelled_section()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-leave-org");
        var userEmail = UniqueEmail("wl-leave-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, userToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Cancelled, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Empty(await WaitlistTestSupport.ListWaitlistAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            // Decisão do responsável: quem sai da fila aparece em Canceladas, com reason Cancelled.
            Assert.Contains(joined.ReservationId.Value, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Cancelled"));
            Assert.DoesNotContain(joined.ReservationId.Value, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Confirmed"));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task User_can_rejoin_the_queue_after_leaving()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-rejoin-org");
        var userEmail = UniqueEmail("wl-rejoin-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var first = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, first.ReservationId!.Value, userToken));

            var again = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            Assert.Equal(HttpStatusCode.Created, again.Status);
            Assert.Equal("Waitlisted", again.ReservationStatus);
            Assert.NotEqual(first.ReservationId, again.ReservationId);
            var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId);
            Assert.Equal(2, statuses.Count);
            Assert.Equal(1, statuses.Count(s => s == MatchReservationStatus.Waitlisted));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            // Enquanto houver Waitlisted ativa, a ocorrência não aparece em nenhuma
            // seção de /me/reservations, nem o desfecho terminal antigo (Cancelled).
            foreach (var section in new[] { "Confirmed", "Pending", "History", "Cancelled" })
            {
                var ids = await WaitlistTestSupport.MySectionIdsAsync(client, userToken, section);
                Assert.DoesNotContain(first.ReservationId!.Value, ids);
                Assert.DoesNotContain(again.ReservationId!.Value, ids);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Waitlisted_occurrence_hides_old_terminal_outcome_and_latest_one_returns_after_leaving_the_queue()
    {
        // Regra A2 (ListMyReservationsUseCase): com Waitlisted ativa na ocorrência,
        // os desfechos terminais antigos dela saem de /me/reservations. Ao sair da
        // fila, volta a aparecer só o mais recente (P-F da spec 0012).
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-latest-org");
        var userEmail = UniqueEmail("wl-latest-user");
        var thirdEmail = UniqueEmail("wl-latest-third");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var (thirdId, _) = await CreateVerifiedUserAsync(factory, client, thirdEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            // 1) Entra na fila e é convidado para a vaga liberada pelo organizador.
            var joined = await ReadReviewOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            var reservationId = joined.ReservationId!.Value;
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);
            var invited = await ReadReviewOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal("Confirmed", invited.ReservationStatus);

            // 2) Cancela a própria vaga: vira desfecho terminal e aparece em Canceladas.
            var cancelled = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, userToken));
            Assert.Equal(HttpStatusCode.OK, cancelled.Status);
            Assert.Equal("Cancelled", cancelled.ReservationStatus);
            Assert.Contains(reservationId, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Cancelled"));

            // 3) Enche a vaga liberada de novo (terceiro convidado), para o usuário precisar de fila.
            var thirdReservationId = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, thirdId);
            var thirdInvited = await ReadReviewOutcomeAsync(await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, thirdReservationId, organizerToken));
            Assert.Equal("Confirmed", thirdInvited.ReservationStatus);

            // 4) Entra na fila de novo: a ocorrência some de todas as seções, inclusive o Cancelled antigo.
            var rejoined = await ReadReviewOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            Assert.Equal(HttpStatusCode.Created, rejoined.Status);
            Assert.Equal("Waitlisted", rejoined.ReservationStatus);
            var rejoinedId = rejoined.ReservationId!.Value;
            foreach (var section in new[] { "Confirmed", "Pending", "History", "Cancelled" })
            {
                var ids = await WaitlistTestSupport.MySectionIdsAsync(client, userToken, section);
                Assert.DoesNotContain(reservationId, ids);
                Assert.DoesNotContain(rejoinedId, ids);
            }

            // 5) Sai da fila: sem reserva ativa nem na fila, só o desfecho mais recente volta a Canceladas.
            var left = await ReadReviewOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, rejoinedId, userToken));
            Assert.Equal(HttpStatusCode.OK, left.Status);

            var cancelledIds = await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Cancelled");
            Assert.Contains(rejoinedId, cancelledIds);
            Assert.DoesNotContain(reservationId, cancelledIds);
            Assert.DoesNotContain(reservationId, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Confirmed"));
            Assert.DoesNotContain(rejoinedId, await WaitlistTestSupport.MySectionIdsAsync(client, userToken, "Confirmed"));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
            await CleanupAsync(factory, thirdEmail);
        }
    }

    [Fact]
    public async Task Leave_works_on_closed_occurrence_without_touching_seats()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-leave-closed-org");
        var userEmail = UniqueEmail("wl-leave-closed-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 1,
                approvalMode: MatchApprovalMode.Manual,
                occurrenceStatus: MatchOccurrenceStatus.Cancelled);
            var waitlisted = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, userId);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlisted, userToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, waitlisted)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Leave_by_someone_else_returns_403_not_reservation_owner()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-leave-403-org");
        var userEmail = UniqueEmail("wl-leave-403-user");
        var otherEmail = UniqueEmail("wl-leave-403-other");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            var byOther = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, otherToken));
            Assert.Equal(HttpStatusCode.Forbidden, byOther.Status);
            Assert.Equal(WaitlistTestSupport.NotOwnerProblemType, byOther.ProblemType);

            var byOrganizer = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.Forbidden, byOrganizer.Status);
            Assert.Equal(WaitlistTestSupport.NotOwnerProblemType, byOrganizer.ProblemType);

            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Leave_of_confirmed_reservation_returns_409_and_does_not_release_the_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-leave-conf-org");
        var userEmail = UniqueEmail("wl-leave-conf-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.WithFreeSeatAsync(factory, organizerId, MatchApprovalMode.Automatic);
            var confirmed = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            Assert.Equal("Confirmed", confirmed.ReservationStatus);

            var outcome = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, confirmed.ReservationId!.Value, userToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(WaitlistTestSupport.NotWaitlistedProblemType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Leave_is_idempotent_and_cancel_on_waitlisted_returns_409_reservation_not_active()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-leave-idem-org");
        var userEmail = UniqueEmail("wl-leave-idem-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));

            var first = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, userToken));
            var second = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, userToken));
            Assert.Equal(HttpStatusCode.OK, first.Status);
            Assert.Equal(HttpStatusCode.OK, second.Status);
            Assert.Equal("Cancelled", second.ReservationStatus);

            // Cancelar (rota existente) não serve para quem está na fila: sair é o caminho.
            var fresh = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            var cancel = await ReadOutcomeAsync(await CancelReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, fresh.ReservationId!.Value, userToken));
            Assert.Equal(HttpStatusCode.Conflict, cancel.Status);
            Assert.Equal(WaitlistTestSupport.NotActiveProblemType, cancel.ProblemType);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Waitlisted_user_is_excluded_from_my_sections_and_queue_members_are_isolated()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wl-iso-org");
        var aEmail = UniqueEmail("wl-iso-a");
        var bEmail = UniqueEmail("wl-iso-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, aToken) = await CreateVerifiedUserAsync(factory, client, aEmail);
            var (_, bToken) = await CreateVerifiedUserAsync(factory, client, bEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var a = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, aToken));
            var b = await ReadOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, bToken));

            foreach (var section in new[] { "Confirmed", "Pending", "History", "Cancelled" })
            {
                Assert.DoesNotContain(a.ReservationId!.Value, await WaitlistTestSupport.MySectionIdsAsync(client, aToken, section));
            }

            // A sai da fila; B continua na fila, sem mudança de posição.
            await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, a.ReservationId!.Value, aToken));
            var remaining = await WaitlistTestSupport.ListWaitlistAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken);
            Assert.Equal(new[] { b.ReservationId!.Value }, remaining.Select(item => item.ReservationId).ToArray());

            // A (token de A) tenta sair pela reserva de B: 403, pois a reserva não é dela.
            var crossUser = await ReadOutcomeAsync(await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, b.ReservationId!.Value, aToken));
            Assert.Equal(HttpStatusCode.Forbidden, crossUser.Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, aEmail);
            await CleanupAsync(factory, bEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers locais
    // ---------------------------------------------------------------------

    private static bool HasNextPage(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.GetProperty("hasNextPage").GetBoolean();
    }

    private static Task<HttpResponseMessage> CancelReservationAsync(HttpClient client, Guid matchId, Guid occurrenceId, Guid reservationId, string token) =>
        PostReviewAsync(client, "cancel", matchId, occurrenceId, reservationId, token);

    private static async Task<Guid> ReadUserIdAsync(WebApplicationFactory<Program> factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var normalized = email.ToUpperInvariant();
        return await db.Users.AsNoTracking()
            .Where(user => user.NormalizedUserName == normalized)
            .Select(user => user.Id)
            .SingleAsync();
    }
}
