using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.CancelRemoveTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>Tipos de problema e suporte próprios de cancelar/remover (spec 0011, fatia 1b).</summary>
internal static class CancelRemoveTestSupport
{
    internal const string NotReservationOwnerType = "https://fecha11.app/errors/not-reservation-owner";
    internal const string ReservationNotActiveType = "https://fecha11.app/errors/reservation-not-active";
    internal const string ReservationNotConfirmedType = "https://fecha11.app/errors/reservation-not-confirmed";
    internal const string CannotRemoveOrganizerType = "https://fecha11.app/errors/cannot-remove-organizer";
    internal const string MatchFrozenType = "https://fecha11.app/errors/match-frozen";

    internal const string Street = "Rua Augusta, 123";
    internal const string ZipCode = "01305000";

    internal static async Task<Guid> ReservationIdOfAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
            .Select(r => r.Id)
            .SingleAsync();
    }

    internal static async Task SetReservationStatusAsync(WebApplicationFactory<Program> factory, Guid reservationId, MatchReservationStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchReservation>()
            .Where(r => r.Id == reservationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, status));
    }

    /// <summary>Força <c>ConfirmedCount</c> (só para montar divergência ou cenário de teste).</summary>
    internal static async Task SetConfirmedCountAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, int confirmedCount)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchOccurrence>()
            .Where(o => o.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.ConfirmedCount, confirmedCount));
    }

    internal static async Task SetApprovalModeAsync(WebApplicationFactory<Program> factory, Guid matchId, MatchApprovalMode mode)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Match>()
            .Where(m => m.Id == matchId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.ApprovalMode, mode));
    }

    internal static async Task<(HttpStatusCode Status, string Raw)> GetDetailsAsync(HttpClient client, string token, Guid matchId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}/{matchId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    internal static int DetailsAvailableSlots(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.GetProperty("availableSlots").GetInt32();
    }

    /// <summary>Endereço só existe no JSON quando não é <c>null</c>/ausente.</summary>
    internal static bool DetailsHasAddress(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.TryGetProperty("address", out var address) && address.ValueKind != JsonValueKind.Null;
    }

    internal static void AssertNoUserOrOrganizerIds(string raw)
    {
        var lowered = raw.ToLowerInvariant();
        Assert.DoesNotContain("\"userid\"", lowered);
        Assert.DoesNotContain("\"organizerid\"", lowered);
    }

    internal static Task<HttpResponseMessage> PatchAsync(HttpClient client, Guid matchId, object body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{MatchesPath}/{matchId}") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    /// <summary>Corpo completo do PATCH com os valores gravados pela fixture, trocando só o nome.</summary>
    internal static Dictionary<string, object?> FrozenBody(DateTimeOffset start, string name, int capacity = 5) => new()
    {
        ["name"] = name,
        ["description"] = null,
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = null,
        ["maxAge"] = null,
        ["isFree"] = true,
        ["pricePerParticipant"] = null,
        ["approvalMode"] = "Automatic",
        ["additionalInstructions"] = null,
        ["startsAt"] = start,
        ["endsAt"] = start.AddHours(2),
        ["totalCapacity"] = capacity,
        ["minimumPlayers"] = 1,
        ["addressStreet"] = Street,
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = ZipCode,
    };

    /// <summary>
    /// Ocorrência "fechada" de três jeitos: <c>open</c> (aberta), <c>match-cancelled</c>
    /// (partida cancelada) e <c>started</c> (ocorrência já começou).
    /// </summary>
    internal static Task<Fixture> InsertFixtureOfKindAsync(WebApplicationFactory<Program> factory, Guid organizerId, string kind)
    {
        switch (kind)
        {
            case "open":
                return InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            case "match-cancelled":
                return InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual, matchStatus: MatchStatus.Cancelled);
            case "started":
                return InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual, startsAt: DateTimeOffset.UtcNow.AddHours(-1));
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "Tipo de fixture desconhecido.");
        }
    }
}

/// <summary>
/// Integração de <c>POST .../reservations/{id}/cancel</c> e <c>/remove</c> (spec 0011, R6, R7, R8, R10, R11, I5, I6)
/// contra Postgres real. Cada teste confere linhas de <c>MatchReservations</c> e <c>ConfirmedCount</c>.
/// </summary>
public sealed class CancelRemoveReservationTests
{
    private const string OpenKind = "open";

    // ---------------------------------------------------------------------
    // CANCELAR
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Cancel_pending_by_owner_returns_200_cancelled_and_keeps_seat_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-cancel-pend-org");
        var playerEmail = UniqueEmail("cr-cancel-pend-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var before = await ReadRowAsync(factory, reservationId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(reservationId, outcome.ReservationId);
            AssertNoUserOrOrganizerIds(outcome.RawBody);

            var after = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Cancelled, after.Status);
            Assert.True(after.UpdatedAt > before.UpdatedAt, "UpdatedAt deve avançar no cancelamento.");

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
    public async Task Cancel_confirmed_by_owner_releases_seat_and_raises_available_slots()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-cancel-conf-org");
        var playerEmail = UniqueEmail("cr-cancel-conf-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var (_, rawBefore) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            Assert.Equal(1, DetailsAvailableSlots(rawBefore));

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, reservationId)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);

            var (status, rawAfter) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(2, DetailsAvailableSlots(rawAfter));
            AssertNoUserOrOrganizerIds(rawAfter);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Organizer_cancels_own_confirmed_reservation_returns_200_and_frees_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-org-own-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, reservationId)).Status);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(0, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Theory]
    [InlineData(OpenKind)]
    [InlineData("match-cancelled")]
    [InlineData("started")]
    public async Task Cancel_of_already_cancelled_is_idempotent_200_and_never_touches_count(string kind)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-idem-org");
        var playerEmail = UniqueEmail("cr-idem-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertFixtureOfKindAsync(factory, organizerId, kind);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Cancelled);
            var before = await ReadRowAsync(factory, reservationId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Cancelled", outcome.ReservationStatus);
            Assert.Equal(reservationId, outcome.ReservationId);

            var after = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Cancelled, after.Status);
            Assert.Equal(before.UpdatedAt, after.UpdatedAt);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Cancel_of_rejected_or_removed_returns_409_reservation_not_active_and_changes_nothing(MatchReservationStatus status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-notactive-org");
        var playerEmail = UniqueEmail("cr-notactive-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, status);
            var before = await ReadRowAsync(factory, reservationId);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(ReservationNotActiveType, outcome.ProblemType);
            Assert.Equal(before.Status, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Pending, "match-cancelled")]
    [InlineData(MatchReservationStatus.Pending, "started")]
    [InlineData(MatchReservationStatus.Confirmed, "match-cancelled")]
    [InlineData(MatchReservationStatus.Confirmed, "started")]
    public async Task Cancel_pending_or_confirmed_in_closed_occurrence_returns_409_occurrence_closed(MatchReservationStatus status, string kind)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-closed-org");
        var playerEmail = UniqueEmail("cr-closed-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertFixtureOfKindAsync(factory, organizerId, kind);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, status);
            var countBefore = (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount;

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);
            Assert.Equal(status, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(countBefore, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Cancel_by_non_owner_returns_403_not_reservation_owner_including_organizer_on_participant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-nonowner-org");
        var playerEmail = UniqueEmail("cr-nonowner-player");
        var strangerEmail = UniqueEmail("cr-nonowner-stranger");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var (_, strangerToken) = await CreateVerifiedUserAsync(factory, client, strangerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var byOrganizer = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.Forbidden, byOrganizer.Status);
            Assert.Equal(NotReservationOwnerType, byOrganizer.ProblemType);

            var byStranger = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, strangerToken));
            Assert.Equal(HttpStatusCode.Forbidden, byStranger.Status);
            Assert.Equal(NotReservationOwnerType, byStranger.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, strangerEmail);
        }
    }

    [Fact]
    public async Task Ownership_is_checked_before_idempotency_and_before_state()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-order-org");
        var playerEmail = UniqueEmail("cr-order-player");
        var strangerEmail = UniqueEmail("cr-order-stranger");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var (_, strangerToken) = await CreateVerifiedUserAsync(factory, client, strangerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var cancelledId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Cancelled);
            var rejectedId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Rejected);

            // Já Cancelled: quem não é dono recebe 403, não o 200 idempotente.
            var strangerOnCancelled = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, cancelledId, strangerToken));
            Assert.Equal(HttpStatusCode.Forbidden, strangerOnCancelled.Status);
            Assert.Equal(NotReservationOwnerType, strangerOnCancelled.ProblemType);

            var organizerOnCancelled = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, cancelledId, organizerToken));
            Assert.Equal(HttpStatusCode.Forbidden, organizerOnCancelled.Status);
            Assert.Equal(NotReservationOwnerType, organizerOnCancelled.ProblemType);

            // Rejected + não dono: 403 vem antes do 409 de estado.
            var strangerOnRejected = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, rejectedId, strangerToken));
            Assert.Equal(HttpStatusCode.Forbidden, strangerOnRejected.Status);
            Assert.Equal(NotReservationOwnerType, strangerOnRejected.ProblemType);

            Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, cancelledId)).Status);
            Assert.Equal(MatchReservationStatus.Rejected, (await ReadRowAsync(factory, rejectedId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, strangerEmail);
        }
    }

    [Fact]
    public async Task Cancel_unknown_or_foreign_reservation_returns_404_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-404-org");
        var playerEmail = UniqueEmail("cr-404-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            // Inexistente.
            var unknown = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, Guid.NewGuid(), playerToken));
            Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
            Assert.Equal(ReservationNotFoundType, unknown.ProblemType);

            // Da mesma partida, mas de outra ocorrência.
            var otherOccurrenceId = await InsertSecondOccurrenceAsync(factory, fixture.MatchId, organizerId, totalCapacity: 3);
            var wrongOccurrence = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, otherOccurrenceId, reservationId, playerToken));
            Assert.Equal(HttpStatusCode.NotFound, wrongOccurrence.Status);
            Assert.Equal(ReservationNotFoundType, wrongOccurrence.ProblemType);

            // De outra partida (ocorrência de outra partida na URL).
            var otherFixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var wrongMatch = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", otherFixture.MatchId, otherFixture.OccurrenceId, reservationId, playerToken));
            Assert.Equal(HttpStatusCode.NotFound, wrongMatch.Status);
            Assert.Equal(ReservationNotFoundType, wrongMatch.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Cancel_without_token_returns_401_and_unverified_user_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-auth-org");
        var playerEmail = UniqueEmail("cr-auth-player");
        var unverifiedEmail = UniqueEmail("cr-auth-unverified");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var confirmedId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            // Reserva do usuário não verificado (inserida direto no banco) para provar que o 403 vem antes do dono.
            var unverifiedReservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, unverifiedId, MatchReservationStatus.Pending);

            using (var noToken = await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, confirmedId, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
            }

            var unverified = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, unverifiedReservationId, unverifiedToken));
            Assert.Equal(HttpStatusCode.Forbidden, unverified.Status);
            Assert.Equal(EmailNotVerifiedType, unverified.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, confirmedId)).Status);
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, unverifiedReservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // REMOVER
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Remove_confirmed_by_organizer_returns_200_removed_and_releases_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-remove-org");
        var playerEmail = UniqueEmail("cr-remove-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Removed", outcome.ReservationStatus);
            Assert.Equal(reservationId, outcome.ReservationId);
            AssertNoUserOrOrganizerIds(outcome.RawBody);
            Assert.Equal(MatchReservationStatus.Removed, (await ReadRowAsync(factory, reservationId)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);

            // Capacidade 3: antes eram 2 confirmados (1 vaga livre); depois da remoção, 1 confirmado (2 livres).
            var (_, raw) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            Assert.Equal(2, DetailsAvailableSlots(raw));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Confirmed)]
    [InlineData(MatchReservationStatus.Pending)]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Organizer_own_reservation_returns_409_cannot_remove_organizer_in_any_status(MatchReservationStatus status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-own-remove-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);
            await SetReservationStatusAsync(factory, reservationId, status);
            var countBefore = (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount;

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            // Mesmo com status "errado" (Pending/Rejected/...), a checagem de organizador vem antes do estado.
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(CannotRemoveOrganizerType, outcome.ProblemType);
            Assert.Equal(status, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(countBefore, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Pending)]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Remove_of_non_confirmed_returns_409_reservation_not_confirmed_and_changes_nothing(MatchReservationStatus status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-notconf-org");
        var playerEmail = UniqueEmail("cr-notconf-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, status);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(ReservationNotConfirmedType, outcome.ProblemType);
            Assert.Equal(status, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Confirmed, "match-cancelled")]
    [InlineData(MatchReservationStatus.Confirmed, "started")]
    public async Task Remove_confirmed_in_closed_occurrence_returns_409_occurrence_closed(MatchReservationStatus status, string kind)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-rmclosed-org");
        var playerEmail = UniqueEmail("cr-rmclosed-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertFixtureOfKindAsync(factory, organizerId, kind);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, status);
            var countBefore = (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount;

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(countBefore, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Remove_of_pending_in_closed_occurrence_returns_not_confirmed_before_occurrence_closed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-rmorder-org");
        var playerEmail = UniqueEmail("cr-rmorder-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertFixtureOfKindAsync(factory, organizerId, "started");
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));

            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(ReservationNotConfirmedType, outcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Remove_by_non_organizer_returns_403_not_organizer_including_self_and_organizer_own_reservation()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-rmnon-org");
        var playerEmail = UniqueEmail("cr-rmnon-player");
        var otherEmail = UniqueEmail("cr-rmnon-other");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var playerReservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            var organizerReservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);

            // Outro participante tentando remover o jogador.
            var byOther = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, playerReservationId, otherToken));
            Assert.Equal(HttpStatusCode.Forbidden, byOther.Status);
            Assert.Equal(NotOrganizerType, byOther.ProblemType);

            // O próprio jogador tentando se remover.
            var bySelf = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, playerReservationId, playerToken));
            Assert.Equal(HttpStatusCode.Forbidden, bySelf.Status);
            Assert.Equal(NotOrganizerType, bySelf.ProblemType);

            // Não organizador tentando remover a reserva do organizador: 403 (não 409 cannot-remove-organizer).
            var organizerOwnBySelf = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, organizerReservationId, playerToken));
            Assert.Equal(HttpStatusCode.Forbidden, organizerOwnBySelf.Status);
            Assert.Equal(NotOrganizerType, organizerOwnBySelf.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, playerReservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Remove_unknown_or_foreign_reservation_returns_404_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-rm404-org");
        var playerEmail = UniqueEmail("cr-rm404-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var unknown = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, Guid.NewGuid(), organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
            Assert.Equal(ReservationNotFoundType, unknown.ProblemType);

            var otherOccurrenceId = await InsertSecondOccurrenceAsync(factory, fixture.MatchId, organizerId, totalCapacity: 3);
            var wrongOccurrence = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, otherOccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, wrongOccurrence.Status);
            Assert.Equal(ReservationNotFoundType, wrongOccurrence.ProblemType);

            var otherFixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var wrongMatch = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", otherFixture.MatchId, otherFixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.NotFound, wrongMatch.Status);
            Assert.Equal(ReservationNotFoundType, wrongMatch.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Remove_without_token_returns_401_and_unverified_organizer_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-rmauth-org");
        var playerEmail = UniqueEmail("cr-rmauth-player");
        var unverifiedEmail = UniqueEmail("cr-rmauth-unverified");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            using (var noToken = await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
            }

            var unverified = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, unverifiedToken));
            Assert.Equal(HttpStatusCode.Forbidden, unverified.Status);
            Assert.Equal(EmailNotVerifiedType, unverified.ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Divergência forçada: ConfirmedCount = 0 com uma linha Confirmed.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Forced_divergence_makes_cancel_and_remove_return_500_and_keep_state_intact()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-div-org");
        var playerEmail = UniqueEmail("cr-div-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await SetConfirmedCountAsync(factory, fixture.OccurrenceId, 0);
            var before = await ReadRowAsync(factory, reservationId);

            using (var remove = await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, remove.StatusCode);
            }

            var afterRemove = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Confirmed, afterRemove.Status);
            Assert.Equal(before.UpdatedAt, afterRemove.UpdatedAt);
            Assert.Equal(0, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            using (var cancel = await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, cancel.StatusCode);
            }

            var afterCancel = await ReadRowAsync(factory, reservationId);
            Assert.Equal(MatchReservationStatus.Confirmed, afterCancel.Status);
            Assert.Equal(before.UpdatedAt, afterCancel.UpdatedAt);
            Assert.Equal(0, (await ReadStateAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Efeitos colaterais (I6) e P-E.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Confirmation_of_other_user_freezes_patch_and_cancelling_last_one_unfreezes_it()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-freeze-cancel-org");
        var playerEmail = UniqueEmail("cr-freeze-cancel-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);

            using (var free = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome A"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, free.StatusCode);
            }

            var joined = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, joined.Status);
            Assert.Equal("Confirmed", joined.ReservationStatus);

            using (var frozen = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome B"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
                Assert.Equal(MatchFrozenType, await ProblemTypeOfAsync(frozen));
            }

            var cancel = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, playerToken));
            Assert.Equal(HttpStatusCode.OK, cancel.Status);

            using (var unfrozen = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome B"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, unfrozen.StatusCode);
            }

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
    public async Task Confirmation_of_other_user_freezes_patch_and_removing_last_one_unfreezes_it()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-freeze-remove-org");
        var playerEmail = UniqueEmail("cr-freeze-remove-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);

            var joined = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, joined.Status);

            using (var frozen = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome B"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
                Assert.Equal(MatchFrozenType, await ProblemTypeOfAsync(frozen));
            }

            var remove = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, joined.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.OK, remove.Status);

            using (var unfrozen = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome B"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, unfrozen.StatusCode);
            }

            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Organizer_cancelling_own_reservation_keeps_address_and_leaves_patch_free()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-orgfree-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            var organizerReservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);

            var cancel = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, organizerReservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, cancel.Status);

            var (status, raw) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(DetailsHasAddress(raw), "O organizador deve continuar vendo o endereço mesmo cancelando a própria reserva.");
            Assert.Contains(Street, raw);
            AssertNoUserOrOrganizerIds(raw);

            using (var patch = await PatchAsync(client, fixture.MatchId, FrozenBody(start, "Nome livre"), organizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
            }

            Assert.Equal(0, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("remove")]
    public async Task Participant_who_cancelled_or_was_removed_loses_address_in_details(string action)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-addr-org");
        var playerEmail = UniqueEmail("cr-addr-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            var joined = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, joined.Status);
            var reservationId = joined.ReservationId!.Value;

            var (_, beforeRaw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            Assert.True(DetailsHasAddress(beforeRaw), "Participante confirmado deve ver o endereço (pré-condição).");

            var token = action == "cancel" ? playerToken : organizerToken;
            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, action, fixture.MatchId, fixture.OccurrenceId, reservationId, token));
            Assert.Equal(HttpStatusCode.OK, outcome.Status);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.False(DetailsHasAddress(raw), "Reserva cancelada/removida não pode receber o endereço.");
            Assert.DoesNotContain(Street, raw);
            Assert.DoesNotContain(ZipCode, raw);
            AssertNoUserOrOrganizerIds(raw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Organizer_cancels_own_then_rerequests_in_manual_mode_and_approves_self()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-selfapprove-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var firstId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);

            var cancel = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, firstId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, cancel.Status);
            Assert.Equal(0, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            var rerequest = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken));
            Assert.Equal(HttpStatusCode.Created, rerequest.Status);
            Assert.Equal("Pending", rerequest.ReservationStatus);
            var newId = rerequest.ReservationId!.Value;

            var approve = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, newId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, approve.Status);
            Assert.Equal("Confirmed", approve.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Rejected_participant_rerequesting_in_automatic_mode_returns_to_confirmed_P_E()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-pe-rej-org");
        var playerEmail = UniqueEmail("cr-pe-rej-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var first = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal("Pending", first.ReservationStatus);
            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, first.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.OK, reject.Status);

            // P-E: a partida passa para automática; o novo pedido já confirma.
            await SetApprovalModeAsync(factory, fixture.MatchId, MatchApprovalMode.Automatic);
            var again = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));

            Assert.Equal(HttpStatusCode.Created, again.Status);
            Assert.Equal("Confirmed", again.ReservationStatus);
            Assert.NotEqual(first.ReservationId, again.ReservationId);

            var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, (await ReadRowAsync(factory, again.ReservationId!.Value)).UserId);
            Assert.Contains(MatchReservationStatus.Rejected, statuses);
            Assert.Contains(MatchReservationStatus.Confirmed, statuses);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Rejected_participant_rerequesting_in_manual_mode_is_pending_again()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-pe-rejman-org");
        var playerEmail = UniqueEmail("cr-pe-rejman-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var first = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            var reject = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, first.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.OK, reject.Status);

            var again = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, again.Status);
            Assert.Equal("Pending", again.ReservationStatus);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Removed_participant_rerequesting_in_automatic_mode_returns_to_confirmed_P_E()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cr-pe-rm-org");
        var playerEmail = UniqueEmail("cr-pe-rm-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Automatic);

            var first = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal("Confirmed", first.ReservationStatus);
            var remove = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, first.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.OK, remove.Status);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            // P-E: removido que pede de novo em modo automático volta a Confirmed na hora.
            var again = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, again.Status);
            Assert.Equal("Confirmed", again.ReservationStatus);
            Assert.Equal(2, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    private static async Task<string?> ProblemTypeOfAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }
}
