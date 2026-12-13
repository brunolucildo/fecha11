using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using static Fecha11.Api.Tests.Reservations.CancelRemoveTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Integração de <c>PATCH .../reservations/{id}/payment-status</c> e do campo <c>paymentStatus</c> da lista
/// (spec 0028, R1, R2, R5, R6, R7) contra Postgres real.
/// </summary>
public sealed class PaymentTrackingTests
{
    private const string NotApplicableType = "https://fecha11.app/errors/payment-not-applicable";
    private const string CancelledType = "https://fecha11.app/errors/occurrence-cancelled";

    private sealed record World(
        Guid OrganizerId,
        string OrganizerToken,
        Guid PlayerId,
        string PlayerToken,
        Guid MatchId,
        Guid OccurrenceId,
        Guid PlayerReservationId);

    private sealed record PaymentRow(
        ReservationPaymentStatus Payment,
        DateTimeOffset? PaymentUpdatedAt,
        DateTimeOffset UpdatedAt);

    private static async Task<World> WorldAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string organizerEmail,
        string playerEmail,
        bool paid = true)
    {
        var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
        var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
        var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
        if (paid)
        {
            await MakePaidAsync(factory, fixture.MatchId);
        }

        var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
        return new World(organizerId, organizerToken, playerId, playerToken, fixture.MatchId, fixture.OccurrenceId, reservationId);
    }

    private static async Task MakePaidAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Match>()
            .Where(m => m.Id == matchId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.IsFree, false)
                .SetProperty(m => m.PricePerParticipant, 20m));
    }

    private static Task<HttpResponseMessage> PatchPaymentAsync(
        HttpClient client,
        Guid matchId,
        Guid occurrenceId,
        Guid reservationId,
        object? body,
        string? token)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/reservations/{reservationId}/payment-status")
        {
            Content = JsonContent.Create(body),
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, World w, string status, Guid? reservationId = null, string? token = null) =>
        PatchPaymentAsync(client, w.MatchId, w.OccurrenceId, reservationId ?? w.PlayerReservationId, new { status }, token ?? w.OrganizerToken);

    private static async Task<string?> ProblemTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    private static async Task<PaymentRow> ReadPaymentAsync(WebApplicationFactory<Program> factory, Guid reservationId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.Id == reservationId)
            .Select(r => new PaymentRow(r.PaymentStatus, r.PaymentUpdatedAt, r.UpdatedAt))
            .SingleAsync();
    }

    private static async Task<JsonElement> ListConfirmedAsync(HttpClient client, World w)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/matches/{w.MatchId}/occurrences/{w.OccurrenceId}/reservations?status=Confirmed");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", w.OrganizerToken);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("items").Clone();
    }

    [Fact]
    public async Task Organizer_marks_paid_then_reverts_idempotently_without_touching_UpdatedAt()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-mark-org");
        var playerEmail = UniqueEmail("pay-mark-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            var before = await ReadPaymentAsync(factory, w.PlayerReservationId);
            Assert.Equal(ReservationPaymentStatus.Pending, before.Payment);
            Assert.Null(before.PaymentUpdatedAt);

            using var paid = await SetAsync(client, w, "Paid");
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            var raw = await paid.Content.ReadAsStringAsync();
            AssertNoUserOrOrganizerIds(raw);
            using (var json = JsonDocument.Parse(raw))
            {
                Assert.Equal("Paid", json.RootElement.GetProperty("paymentStatus").GetString());
                Assert.Equal(w.PlayerReservationId, json.RootElement.GetProperty("reservationId").GetGuid());
            }

            var afterPaid = await ReadPaymentAsync(factory, w.PlayerReservationId);
            Assert.Equal(ReservationPaymentStatus.Paid, afterPaid.Payment);
            Assert.NotNull(afterPaid.PaymentUpdatedAt);
            Assert.Equal(before.UpdatedAt, afterPaid.UpdatedAt);

            using var again = await SetAsync(client, w, "Paid");
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);

            using var reverted = await SetAsync(client, w, "Pending");
            Assert.Equal(HttpStatusCode.OK, reverted.StatusCode);
            var afterRevert = await ReadPaymentAsync(factory, w.PlayerReservationId);
            Assert.Equal(ReservationPaymentStatus.Pending, afterRevert.Payment);
            Assert.Equal(before.UpdatedAt, afterRevert.UpdatedAt);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Non_organizer_gets_403_and_status_is_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-403-org");
        var playerEmail = UniqueEmail("pay-403-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);

            using var response = await SetAsync(client, w, "Paid", token: w.PlayerToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(NotOrganizerType, await ProblemTypeAsync(response));
            Assert.Equal(ReservationPaymentStatus.Pending, (await ReadPaymentAsync(factory, w.PlayerReservationId)).Payment);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Anonymous_gets_401_and_invalid_status_gets_400()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-400-org");
        var playerEmail = UniqueEmail("pay-400-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);

            using var anonymous = await PatchPaymentAsync(client, w.MatchId, w.OccurrenceId, w.PlayerReservationId, new { status = "Paid" }, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            foreach (var body in new object?[] { new { status = "Refunded" }, new { status = (string?)null }, new { }, null })
            {
                using var invalid = await PatchPaymentAsync(client, w.MatchId, w.OccurrenceId, w.PlayerReservationId, body, w.OrganizerToken);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Unknown_or_cross_occurrence_reservation_gets_404()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-404-org");
        var playerEmail = UniqueEmail("pay-404-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            var otherFixture = await InsertOccurrenceAsync(factory, w.OrganizerId, totalCapacity: 5);
            await MakePaidAsync(factory, otherFixture.MatchId);

            using var unknown = await SetAsync(client, w, "Paid", reservationId: Guid.NewGuid());
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal(ReservationNotFoundType, await ProblemTypeAsync(unknown));

            using var cross = await PatchPaymentAsync(
                client, otherFixture.MatchId, otherFixture.OccurrenceId, w.PlayerReservationId, new { status = "Paid" }, w.OrganizerToken);
            Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Free_match_and_organizer_row_are_not_applicable()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-na-org");
        var playerEmail = UniqueEmail("pay-na-player");
        try
        {
            var free = await WorldAsync(factory, client, organizerEmail, playerEmail, paid: false);
            using var onFree = await SetAsync(client, free, "Paid");
            Assert.Equal(HttpStatusCode.Conflict, onFree.StatusCode);
            Assert.Equal(NotApplicableType, await ProblemTypeAsync(onFree));

            await MakePaidAsync(factory, free.MatchId);
            var organizerReservationId = await ReservationIdOfAsync(factory, free.OccurrenceId, free.OrganizerId);
            using var onOrganizer = await SetAsync(client, free, "Paid", reservationId: organizerReservationId);
            Assert.Equal(HttpStatusCode.Conflict, onOrganizer.StatusCode);
            Assert.Equal(NotApplicableType, await ProblemTypeAsync(onOrganizer));
            Assert.Equal(ReservationPaymentStatus.Pending, (await ReadPaymentAsync(factory, organizerReservationId)).Payment);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Pending)]
    [InlineData(MatchReservationStatus.Waitlisted)]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Non_confirmed_reservation_gets_409(MatchReservationStatus status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail($"pay-nc-org-{status}");
        var playerEmail = UniqueEmail($"pay-nc-player-{status}");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            await SetReservationStatusAsync(factory, w.PlayerReservationId, status);

            using var response = await SetAsync(client, w, "Paid");

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(ReservationNotConfirmedType, await ProblemTypeAsync(response));
            Assert.Equal(ReservationPaymentStatus.Pending, (await ReadPaymentAsync(factory, w.PlayerReservationId)).Payment);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData("match")]
    [InlineData("occurrence")]
    public async Task Cancelled_match_or_occurrence_blocks_new_marks_but_not_after_the_game_started(string kind)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail($"pay-can-org-{kind}");
        var playerEmail = UniqueEmail($"pay-can-player-{kind}");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);

            // Depois do início da ocorrência ainda pode marcar (o acerto costuma ser depois do jogo).
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchOccurrence>()
                    .Where(o => o.Id == w.OccurrenceId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(o => o.StartsAt, DateTimeOffset.UtcNow.AddHours(-3))
                        .SetProperty(o => o.EndsAt, DateTimeOffset.UtcNow.AddHours(-1)));
            }

            using var afterGame = await SetAsync(client, w, "Paid");
            Assert.Equal(HttpStatusCode.OK, afterGame.StatusCode);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                if (kind == "match")
                {
                    await db.Set<Match>().Where(m => m.Id == w.MatchId)
                        .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MatchStatus.Cancelled));
                }
                else
                {
                    await db.Set<MatchOccurrence>().Where(o => o.Id == w.OccurrenceId)
                        .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, MatchOccurrenceStatus.Cancelled));
                }
            }

            using var cancelled = await SetAsync(client, w, "Pending");
            Assert.Equal(HttpStatusCode.Conflict, cancelled.StatusCode);
            Assert.Equal(CancelledType, await ProblemTypeAsync(cancelled));
            Assert.Equal(ReservationPaymentStatus.Paid, (await ReadPaymentAsync(factory, w.PlayerReservationId)).Payment);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("remove")]
    public async Task Paid_status_survives_cancel_and_remove(string action)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail($"pay-surv-org-{action}");
        var playerEmail = UniqueEmail($"pay-surv-player-{action}");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            using var paid = await SetAsync(client, w, "Paid");
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

            var token = action == "cancel" ? w.PlayerToken : w.OrganizerToken;
            using var response = await PostReviewAsync(client, action, w.MatchId, w.OccurrenceId, w.PlayerReservationId, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var row = await ReadPaymentAsync(factory, w.PlayerReservationId);
            Assert.Equal(ReservationPaymentStatus.Paid, row.Payment);

            using var later = await SetAsync(client, w, "Pending");
            Assert.Equal(HttpStatusCode.Conflict, later.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Newly_approved_reservation_starts_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-new-org");
        var playerEmail = UniqueEmail("pay-new-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            var (otherId, _) = await CreateVerifiedUserAsync(factory, client, UniqueEmail("pay-new-other"));
            var pendingId = await AddReviewReservationAsync(factory, w.OccurrenceId, otherId, MatchReservationStatus.Pending);

            using var approve = await PostReviewAsync(client, "approve", w.MatchId, w.OccurrenceId, pendingId, w.OrganizerToken);
            Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

            var row = await ReadPaymentAsync(factory, pendingId);
            Assert.Equal(ReservationPaymentStatus.Pending, row.Payment);
            Assert.Null(row.PaymentUpdatedAt);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task List_shows_paymentStatus_only_for_confirmed_non_organizer_in_a_paid_match()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-list-org");
        var playerEmail = UniqueEmail("pay-list-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            using var paid = await SetAsync(client, w, "Paid");
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

            var items = await ListConfirmedAsync(client, w);
            Assert.Equal(2, items.GetArrayLength());
            foreach (var item in items.EnumerateArray())
            {
                if (item.GetProperty("isOrganizer").GetBoolean())
                {
                    Assert.Equal(JsonValueKind.Null, item.GetProperty("paymentStatus").ValueKind);
                }
                else
                {
                    Assert.Equal("Paid", item.GetProperty("paymentStatus").GetString());
                }
            }

            await using var freeFactory = new MatchTestFactory();
            using var freeClient = freeFactory.CreateClient();
            var freeOrganizerEmail = UniqueEmail("pay-list-free-org");
            var freePlayerEmail = UniqueEmail("pay-list-free-player");
            try
            {
                var free = await WorldAsync(freeFactory, freeClient, freeOrganizerEmail, freePlayerEmail, paid: false);
                var freeItems = await ListConfirmedAsync(freeClient, free);
                Assert.All(
                    freeItems.EnumerateArray(),
                    item => Assert.Equal(JsonValueKind.Null, item.GetProperty("paymentStatus").ValueKind));
            }
            finally
            {
                await CleanupAsync(freeFactory, freeOrganizerEmail);
                await CleanupAsync(freeFactory, freePlayerEmail);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> GetSummaryAsync(
        HttpClient client, Guid matchId, Guid occurrenceId, string token)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/reservations/payment-summary");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        var raw = await response.Content.ReadAsStringAsync();
        AssertNoUserOrOrganizerIds(raw);
        return (response.StatusCode, JsonDocument.Parse(raw).RootElement.Clone());
    }

    [Fact]
    public async Task Summary_counts_paid_and_pending_confirmed_excluding_organizer_and_other_statuses()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-sum-org");
        var playerEmail = UniqueEmail("pay-sum-player");
        var secondEmail = UniqueEmail("pay-sum-second");
        var thirdEmail = UniqueEmail("pay-sum-third");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);
            var (secondId, _) = await CreateVerifiedUserAsync(factory, client, secondEmail);
            var (thirdId, _) = await CreateVerifiedUserAsync(factory, client, thirdEmail);
            await AddReviewReservationAsync(factory, w.OccurrenceId, secondId, MatchReservationStatus.Confirmed);
            await AddReviewReservationAsync(factory, w.OccurrenceId, thirdId, MatchReservationStatus.Pending);
            (await SetAsync(client, w, "Paid")).Dispose();

            var (status, body) = await GetSummaryAsync(client, w.MatchId, w.OccurrenceId, w.OrganizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(body.GetProperty("applicable").GetBoolean());
            Assert.Equal(20m, body.GetProperty("pricePerParticipant").GetDecimal());
            Assert.Equal(1, body.GetProperty("paidCount").GetInt32());
            Assert.Equal(1, body.GetProperty("pendingCount").GetInt32());
            Assert.Equal(20m, body.GetProperty("amountPaid").GetDecimal());
            Assert.Equal(20m, body.GetProperty("amountPending").GetDecimal());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, secondEmail);
            await CleanupAsync(factory, thirdEmail);
        }
    }

    [Fact]
    public async Task Summary_of_free_match_is_not_applicable_and_zeroed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-sum-free-org");
        var playerEmail = UniqueEmail("pay-sum-free-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail, paid: false);

            var (status, body) = await GetSummaryAsync(client, w.MatchId, w.OccurrenceId, w.OrganizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.False(body.GetProperty("applicable").GetBoolean());
            Assert.Equal(0, body.GetProperty("paidCount").GetInt32());
            Assert.Equal(0m, body.GetProperty("amountPending").GetDecimal());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Summary_requires_organizer_and_existing_occurrence_and_survives_cancellation()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-sum-perm-org");
        var playerEmail = UniqueEmail("pay-sum-perm-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);

            var (forbidden, _) = await GetSummaryAsync(client, w.MatchId, w.OccurrenceId, w.PlayerToken);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden);

            var (missing, _) = await GetSummaryAsync(client, w.MatchId, Guid.NewGuid(), w.OrganizerToken);
            Assert.Equal(HttpStatusCode.NotFound, missing);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<Match>().Where(m => m.Id == w.MatchId)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MatchStatus.Cancelled));
            }

            var (cancelled, body) = await GetSummaryAsync(client, w.MatchId, w.OccurrenceId, w.OrganizerToken);
            Assert.Equal(HttpStatusCode.OK, cancelled);
            Assert.Equal(1, body.GetProperty("pendingCount").GetInt32());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    private static async Task<JsonElement> DetailsOfAsync(HttpClient client, string token, Guid matchId)
    {
        var (status, raw) = await GetDetailsAsync(client, token, matchId);
        Assert.Equal(HttpStatusCode.OK, status);
        AssertNoUserOrOrganizerIds(raw);
        return JsonDocument.Parse(raw).RootElement.Clone();
    }

    private static string? MyPayment(JsonElement details) =>
        details.TryGetProperty("myPaymentStatus", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    [Fact]
    public async Task Participant_sees_own_payment_status_and_it_follows_the_organizer_marks()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-mine-org");
        var playerEmail = UniqueEmail("pay-mine-player");
        try
        {
            var w = await WorldAsync(factory, client, organizerEmail, playerEmail);

            Assert.Equal("Pending", MyPayment(await DetailsOfAsync(client, w.PlayerToken, w.MatchId)));

            (await SetAsync(client, w, "Paid")).Dispose();
            Assert.Equal("Paid", MyPayment(await DetailsOfAsync(client, w.PlayerToken, w.MatchId)));

            (await SetAsync(client, w, "Pending")).Dispose();
            Assert.Equal("Pending", MyPayment(await DetailsOfAsync(client, w.PlayerToken, w.MatchId)));

            Assert.Null(MyPayment(await DetailsOfAsync(client, w.OrganizerToken, w.MatchId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Payment_status_is_null_in_free_match_for_non_confirmed_and_for_strangers()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("pay-mine-null-org");
        var playerEmail = UniqueEmail("pay-mine-null-player");
        var strangerEmail = UniqueEmail("pay-mine-null-stranger");
        try
        {
            var free = await WorldAsync(factory, client, organizerEmail, playerEmail, paid: false);
            Assert.Null(MyPayment(await DetailsOfAsync(client, free.PlayerToken, free.MatchId)));

            await MakePaidAsync(factory, free.MatchId);
            var (_, strangerToken) = await CreateVerifiedUserAsync(factory, client, strangerEmail);
            Assert.Null(MyPayment(await DetailsOfAsync(client, strangerToken, free.MatchId)));

            await SetReservationStatusAsync(factory, free.PlayerReservationId, MatchReservationStatus.Pending);
            Assert.Null(MyPayment(await DetailsOfAsync(client, free.PlayerToken, free.MatchId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, strangerEmail);
        }
    }
}
