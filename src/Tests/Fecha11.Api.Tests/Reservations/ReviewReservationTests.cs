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

namespace Fecha11.Api.Tests.Reservations;

/// <summary>Suporte compartilhado pelos testes de aprovação/rejeição (spec 0011, fatia 1a).</summary>
internal static class ReviewReservationTestSupport
{
    internal const string ReservationNotFoundType = "https://fecha11.app/errors/reservation-not-found";
    internal const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    internal const string ReservationNotPendingType = "https://fecha11.app/errors/reservation-not-pending";

    internal sealed record ReviewOutcome(
        HttpStatusCode Status,
        string? ProblemType,
        string? ReservationStatus,
        Guid? ReservationId,
        string RawBody);

    internal sealed record ReservationRow(
        MatchReservationStatus Status,
        DateTimeOffset UpdatedAt,
        Guid UserId,
        Guid OccurrenceId);

    internal sealed record ReviewRequest(
        string Action,
        Guid MatchId,
        Guid OccurrenceId,
        Guid ReservationId,
        string? Token);

    internal static Task<HttpResponseMessage> PostReviewAsync(
        HttpClient client,
        string action,
        Guid matchId,
        Guid occurrenceId,
        Guid reservationId,
        string? token)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/reservations/{reservationId}/{action}");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static async Task<ReviewOutcome> ReadReviewOutcomeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ReviewOutcome(response.StatusCode, null, null, null, body);
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        {
            return new ReviewOutcome(response.StatusCode, type.GetString(), null, null, body);
        }

        return new ReviewOutcome(
            response.StatusCode,
            null,
            root.GetProperty("status").GetString(),
            root.GetProperty("reservationId").GetGuid(),
            body);
    }

    /// <summary>
    /// Reserva inserida direto no banco. Se <paramref name="status"/> for
    /// <c>Confirmed</c>, incrementa <c>ConfirmedCount</c> na mesma operação
    /// para manter a invariante (<c>ConfirmedCount</c> = linhas Confirmed).
    /// </summary>
    internal static async Task<Guid> AddReviewReservationAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status)
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = id,
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();

        if (status == MatchReservationStatus.Confirmed)
        {
            await db.Set<MatchOccurrence>()
                .Where(occurrence => occurrence.Id == occurrenceId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.ConfirmedCount, o => o.ConfirmedCount + 1));
        }

        return id;
    }

    /// <summary>Segunda ocorrência da mesma partida (com o organizador Confirmed, como a fixture padrão).</summary>
    internal static async Task<Guid> InsertSecondOccurrenceAsync(
        WebApplicationFactory<Program> factory,
        Guid matchId,
        Guid organizerId,
        int totalCapacity)
    {
        var occurrenceId = Guid.NewGuid();
        var start = FutureStart().AddDays(1);
        var now = DateTimeOffset.UtcNow;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchOccurrence>().Add(new MatchOccurrence
        {
            Id = occurrenceId,
            MatchId = matchId,
            StartsAt = start,
            EndsAt = start.AddHours(2),
            TotalCapacity = totalCapacity,
            MinimumPlayers = 1,
            ConfirmedCount = 1,
            Status = MatchOccurrenceStatus.Active,
        });
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = organizerId,
            Status = MatchReservationStatus.Confirmed,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        return occurrenceId;
    }

    /// <summary>
    /// Libera a reserva confirmada do próprio organizador (Cancelled) e zera
    /// <c>ConfirmedCount</c>, para o organizador poder pedir vaga de novo
    /// (índice parcial Pending/Confirmed por usuário e ocorrência).
    /// </summary>
    internal static async Task CancelOrganizerSeatAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, Guid organizerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchReservation>()
            .Where(r => r.OccurrenceId == occurrenceId && r.UserId == organizerId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, MatchReservationStatus.Cancelled));
        await db.Set<MatchOccurrence>()
            .Where(o => o.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.ConfirmedCount, 0));
    }

    internal static async Task<ReservationRow> ReadRowAsync(WebApplicationFactory<Program> factory, Guid reservationId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.Id == reservationId)
            .Select(r => new ReservationRow(r.Status, r.UpdatedAt, r.UserId, r.OccurrenceId))
            .SingleAsync();
    }
}

public sealed class ReviewReservationTests
{
    [Fact]
    public async Task Approve_pending_in_manual_mode_confirms_and_consumes_one_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-approve-org");
        var playerEmail = UniqueEmail("rev-approve-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var before = await ReadRowAsync(factory, reservationId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);
            Assert.Equal(reservationId, outcome.ReservationId);

            var after = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Confirmed, after.Status);
            Assert.True(after.UpdatedAt > before.UpdatedAt, "UpdatedAt deve avançar na aprovação.");

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Reject_pending_rejects_and_does_not_touch_seat_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-reject-org");
        var playerEmail = UniqueEmail("rev-reject-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var before = await ReadRowAsync(factory, reservationId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Rejected", outcome.ReservationStatus);

            var after = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Rejected, after.Status);
            Assert.True(after.UpdatedAt > before.UpdatedAt, "UpdatedAt deve avançar na rejeição.");

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approve_and_reject_without_token_return_401_and_change_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-401-org");
        var playerEmail = UniqueEmail("rev-401-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using var approve = await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, token: null);
            Assert.Equal(HttpStatusCode.Unauthorized, approve.StatusCode);
            using var reject = await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, token: null);
            Assert.Equal(HttpStatusCode.Unauthorized, reject.StatusCode);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approve_and_reject_by_unverified_user_return_403_email_not_verified_and_change_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-403-org");
        var playerEmail = UniqueEmail("rev-403-player");
        var unverifiedEmail = UniqueEmail("rev-403-unverified");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, unverifiedToken));
            Assert.Equal(HttpStatusCode.Forbidden, approve.Status);
            Assert.Equal(EmailNotVerifiedType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, unverifiedToken));
            Assert.Equal(HttpStatusCode.Forbidden, reject.Status);
            Assert.Equal(EmailNotVerifiedType, reject.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    [Fact]
    public async Task Unknown_reservation_returns_404_reservation_not_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-404-unknown-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, Guid.NewGuid(), organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, approve.Status);
            Assert.Equal(ReservationNotFoundType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, Guid.NewGuid(), organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, reject.Status);
            Assert.Equal(ReservationNotFoundType, reject.ProblemType);

            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Reservation_of_another_occurrence_or_another_match_returns_404_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-404-scope-org");
        var playerEmail = UniqueEmail("rev-404-scope-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            var fixtureA = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var otherOccurrenceOfA = await InsertSecondOccurrenceAsync(factory, fixtureA.MatchId, organizerId, totalCapacity: 3);
            var fixtureB = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var reservationOfA = await AddReviewReservationAsync(factory, fixtureA.OccurrenceId, playerId, MatchReservationStatus.Pending);

            // Mesma partida, outra ocorrência.
            var sameMatchOtherOccurrence = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixtureA.MatchId, otherOccurrenceOfA, reservationOfA, organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, sameMatchOtherOccurrence.Status);
            Assert.Equal(ReservationNotFoundType, sameMatchOtherOccurrence.ProblemType);

            // Ocorrência da partida B informada com o id da partida A.
            var otherMatch = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixtureB.MatchId, fixtureA.OccurrenceId, reservationOfA, organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, otherMatch.Status);
            Assert.Equal(ReservationNotFoundType, otherMatch.ProblemType);

            var row = await ReadRowAsync(factory, reservationOfA);
            Assert.Equal(MatchReservationStatus.Pending, row.Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixtureA.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Participant_approving_or_rejecting_returns_403_not_organizer_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-403org-org");
        var playerEmail = UniqueEmail("rev-403org-player");
        var otherEmail = UniqueEmail("rev-403org-other");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, otherToken));
            Assert.Equal(HttpStatusCode.Forbidden, approve.Status);
            Assert.Equal(NotOrganizerType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, otherToken));
            Assert.Equal(HttpStatusCode.Forbidden, reject.Status);
            Assert.Equal(NotOrganizerType, reject.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Requester_cannot_approve_or_reject_own_reservation_returns_403_not_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-self-org");
        var playerEmail = UniqueEmail("rev-self-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));
            Assert.Equal(HttpStatusCode.Forbidden, approve.Status);
            Assert.Equal(NotOrganizerType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));
            Assert.Equal(HttpStatusCode.Forbidden, reject.Status);
            Assert.Equal(NotOrganizerType, reject.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Confirmed)]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Reservation_not_pending_returns_409_for_approve_and_reject(MatchReservationStatus status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-np-org");
        var playerEmail = UniqueEmail("rev-np-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, status);
            var before = await ReadRowAsync(factory, reservationId);
            var stateBefore = await AssertInvariantAsync(factory, fixture.OccurrenceId);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(ReservationNotPendingType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, reject.Status);
            Assert.Equal(ReservationNotPendingType, reject.ProblemType);

            var after = await ReadRowAsync(factory, reservationId);
            Assert.Equal(status, after.Status);
            Assert.Equal(before.UpdatedAt, after.UpdatedAt);
            Assert.Equal(stateBefore.ConfirmedCount, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approving_twice_returns_200_then_409_reservation_not_pending_and_counts_once()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-twice-org");
        var playerEmail = UniqueEmail("rev-twice-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var first = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, first.Status);

            var second = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, second.Status);
            Assert.Equal(ReservationNotPendingType, second.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, reject.Status);
            Assert.Equal(ReservationNotPendingType, reject.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Not_pending_is_checked_before_occurrence_closed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-order-org");
        var playerEmail = UniqueEmail("rev-order-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 5,
                approvalMode: MatchApprovalMode.Manual,
                matchStatus: MatchStatus.Cancelled);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(ReservationNotPendingType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, reject.Status);
            Assert.Equal(ReservationNotPendingType, reject.ProblemType);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData("match-cancelled")]
    [InlineData("occurrence-cancelled")]
    [InlineData("occurrence-started")]
    public async Task Approve_and_reject_return_409_occurrence_closed_and_change_nothing(string kind)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-closed-org");
        var playerEmail = UniqueEmail("rev-closed-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            var fixture = kind switch
            {
                "match-cancelled" => await InsertOccurrenceAsync(factory, organizerId, 3, MatchApprovalMode.Manual, matchStatus: MatchStatus.Cancelled),
                "occurrence-cancelled" => await InsertOccurrenceAsync(factory, organizerId, 3, MatchApprovalMode.Manual, occurrenceStatus: MatchOccurrenceStatus.Cancelled),
                _ => await InsertOccurrenceAsync(factory, organizerId, 3, MatchApprovalMode.Manual, startsAt: DateTimeOffset.UtcNow.AddHours(-1)),
            };

            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(OccurrenceClosedType, approve.ProblemType);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, reject.Status);
            Assert.Equal(OccurrenceClosedType, reject.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approval_on_last_seat_returns_409_occurrence_full_and_keeps_reservation_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-full-org");
        var firstEmail = UniqueEmail("rev-full-first");
        var secondEmail = UniqueEmail("rev-full-second");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (firstId, _) = await CreateVerifiedUserAsync(factory, client, firstEmail);
            var (secondId, _) = await CreateVerifiedUserAsync(factory, client, secondEmail);
            // Capacidade 2 com o organizador dentro: a última vaga é a da primeira aprovação.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var firstReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, firstId, MatchReservationStatus.Pending);
            var secondReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, secondId, MatchReservationStatus.Pending);

            var first = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, firstReservation, organizerToken));
            Assert.Equal(HttpStatusCode.OK, first.Status);
            Assert.Equal("Confirmed", first.ReservationStatus);

            var second = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, secondReservation, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, second.Status);
            Assert.Equal(OccurrenceFullType, second.ProblemType);

            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, secondReservation)).Status);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(1, state.Statuses.Count(s => s == MatchReservationStatus.Pending));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, firstEmail);
            await CleanupAsync(factory, secondEmail);
        }
    }

    [Fact]
    public async Task Approve_revalidates_age_and_returns_422_while_reject_is_still_allowed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-age-org");
        var playerEmail = UniqueEmail("rev-age-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            await SetBirthDateAsync(factory, playerId, DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-40)));
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual, minAge: 18, maxAge: 30);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, approve.Status);
            Assert.Equal(AgeNotAllowedType, approve.ProblemType);
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, reject.Status);
            Assert.Equal("Rejected", reject.ReservationStatus);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approve_without_birth_date_in_limited_match_returns_422_birth_date_required_and_reject_is_allowed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-bd-org");
        var playerEmail = UniqueEmail("rev-bd-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual, minAge: 18, maxAge: 30);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, approve.Status);
            Assert.Equal(BirthDateRequiredType, approve.ProblemType);
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);

            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, reject.Status);
            Assert.Equal("Rejected", reject.ReservationStatus);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Pending_from_match_that_became_automatic_is_still_approvable()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-auto-org");
        var playerEmail = UniqueEmail("rev-auto-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            // Pendente criado no modo manual; a partida depois virou automática.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Automatic);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, approve.Status);
            Assert.Equal("Confirmed", approve.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Organizer_can_approve_own_pending_reservation()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-self-approve-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            // Organizador libera a própria vaga e pede de novo (pendente).
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);
            var ownPending = await AddReviewReservationAsync(factory, fixture.OccurrenceId, organizerId, MatchReservationStatus.Pending);

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, ownPending, organizerToken));
            Assert.Equal(HttpStatusCode.OK, approve.Status);
            Assert.Equal("Confirmed", approve.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, ownPending)).Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Review_responses_expose_only_reservation_id_and_status_never_user_or_organizer_ids()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rev-json-org");
        var playerEmail = UniqueEmail("rev-json-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using var approveResponse = await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            var approveBody = await approveResponse.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);

            using var approveJson = JsonDocument.Parse(approveBody);
            var propertyNames = approveJson.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "reservationId", "status" }, propertyNames);
            Assert.DoesNotContain(organizerId.ToString(), approveBody);
            Assert.DoesNotContain(playerId.ToString(), approveBody);
            Assert.DoesNotContain("userId", approveBody, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("organizerId", approveBody, StringComparison.OrdinalIgnoreCase);

            // Erro 409 (não pendente) também não expõe ids de usuário.
            using var conflict = await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            var conflictBody = await conflict.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.DoesNotContain(organizerId.ToString(), conflictBody);
            Assert.DoesNotContain(playerId.ToString(), conflictBody);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }
}
