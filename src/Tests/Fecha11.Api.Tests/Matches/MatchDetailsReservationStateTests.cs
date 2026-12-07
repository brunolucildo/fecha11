using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.CancelRemoveTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0011, fatia 1c (B1): campos de estado do usuário em
/// <c>GET /api/v1/matches/{id}</c> — <c>isOrganizer</c>, <c>myReservationId</c>,
/// <c>myReservationStatus</c> e <c>myLastOutcome</c> — por papel e estado da
/// reserva, contra Postgres real. Fixtures de ocorrência: organizador com
/// reserva <c>Confirmed</c> (padrão da 0010); reservas dos participantes
/// gravadas direto no banco ou criadas pelos endpoints reais.
/// </summary>
public sealed class MatchDetailsReservationStateTests
{
    // ---------------------------------------------------------------------
    // isOrganizer
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Is_organizer_is_true_only_for_the_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-isorg-org");
        var playerEmail = UniqueEmail("mds-isorg-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var organizerJson = await ReadDetailsAsync(client, organizerToken, fixture.MatchId);
            var playerJson = await ReadDetailsAsync(client, playerToken, fixture.MatchId);

            Assert.True(organizerJson.RootElement.GetProperty("isOrganizer").GetBoolean());
            Assert.False(playerJson.RootElement.GetProperty("isOrganizer").GetBoolean());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Sem reserva e estados ativos.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Without_reservation_my_reservation_id_status_and_outcome_are_null()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-none-org");
        var playerEmail = UniqueEmail("mds-none-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            using var json = await ReadDetailsAsync(client, playerToken, fixture.MatchId);
            var root = json.RootElement;

            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("address").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Pending_exposes_reservation_id_and_no_outcome_and_no_address()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-pend-org");
        var playerEmail = UniqueEmail("mds-pend-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(reservationId, root.GetProperty("myReservationId").GetGuid());
            Assert.Equal("Pending", root.GetProperty("myReservationStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.False(DetailsHasAddress(raw));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Confirmed_exposes_reservation_id_no_outcome_and_address()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-conf-org");
        var playerEmail = UniqueEmail("mds-conf-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(reservationId, root.GetProperty("myReservationId").GetGuid());
            Assert.Equal("Confirmed", root.GetProperty("myReservationStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.True(DetailsHasAddress(raw));
            Assert.Equal(Street, root.GetProperty("address").GetProperty("street").GetString());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Sem reserva ativa: desfecho da mais recente (Rejected/Removed) ou null (Cancelled).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Rejected_without_active_reservation_shows_last_outcome_and_no_active_fields_or_address()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-rej-org");
        var playerEmail = UniqueEmail("mds-rej-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Rejected);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("Rejected", root.GetProperty("myLastOutcome").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
            Assert.False(DetailsHasAddress(raw));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Removed_without_active_reservation_shows_last_outcome_and_no_address()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-rem-org");
        var playerEmail = UniqueEmail("mds-rem-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Removed);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("Removed", root.GetProperty("myLastOutcome").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
            Assert.False(DetailsHasAddress(raw));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Cancelled_without_active_reservation_has_null_outcome()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-canc-org");
        var playerEmail = UniqueEmail("mds-canc-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Cancelled);

            using var json = await ReadDetailsAsync(client, playerToken, fixture.MatchId);
            var root = json.RootElement;

            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Rejected_then_requests_again_shows_new_active_reservation_and_null_outcome()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-again-org");
        var playerEmail = UniqueEmail("mds-again-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var first = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, first.Status);
            Assert.NotNull(first.ReservationId);

            var rejected = await ReadReviewOutcomeAsync(await PostReviewAsync(
                client, "reject", fixture.MatchId, fixture.OccurrenceId, first.ReservationId!.Value, organizerToken));
            Assert.Equal(HttpStatusCode.OK, rejected.Status);

            var second = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, second.Status);
            Assert.NotNull(second.ReservationId);
            Assert.NotEqual(first.ReservationId, second.ReservationId);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(second.ReservationId, root.GetProperty("myReservationId").GetGuid());
            Assert.Equal("Pending", root.GetProperty("myReservationStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Most_recent_cancelled_over_older_rejected_has_null_outcome()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-hist-org");
        var playerEmail = UniqueEmail("mds-hist-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var now = DateTimeOffset.UtcNow;
            await InsertReservationWithUpdatedAtAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Rejected, now.AddHours(-2));
            await InsertReservationWithUpdatedAtAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Cancelled, now.AddHours(-1));

            using var json = await ReadDetailsAsync(client, playerToken, fixture.MatchId);
            var root = json.RootElement;

            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Organizador cancela a própria reserva.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Organizer_who_cancels_own_reservation_stays_organizer_with_address_and_no_active_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-orgcancel-org");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var organizerReservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);

            var cancel = await ReadReviewOutcomeAsync(await PostReviewAsync(
                client, "cancel", fixture.MatchId, fixture.OccurrenceId, organizerReservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, cancel.Status);
            Assert.Equal("Cancelled", cancel.ReservationStatus);

            var (status, raw) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.True(root.GetProperty("isOrganizer").GetBoolean());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.True(DetailsHasAddress(raw));
            Assert.Equal(Street, root.GetProperty("address").GetProperty("street").GetString());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Privacidade e isolamento entre usuários.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Raw_json_has_no_user_or_organizer_ids_and_no_foreign_ids()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-raw-org");
        var playerEmail = UniqueEmail("mds-raw-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var playerReservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var (organizerStatus, organizerRaw) = await GetDetailsAsync(client, organizerToken, fixture.MatchId);
            var (playerStatus, playerRaw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);

            Assert.Equal(HttpStatusCode.OK, organizerStatus);
            Assert.Equal(HttpStatusCode.OK, playerStatus);

            foreach (var raw in new[] { organizerRaw, playerRaw })
            {
                AssertNoUserOrOrganizerIds(raw);
                Assert.DoesNotContain(organizerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(playerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            }

            // O próprio id da reserva aparece (é do dono), mas não o de nenhum outro usuário.
            Assert.Contains(playerReservationId.ToString(), playerRaw, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Each_user_sees_only_their_own_reservation_values()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("mds-own-org");
        var playerEmail = UniqueEmail("mds-own-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var organizerReservationId = await ReservationIdOfAsync(factory, fixture.OccurrenceId, organizerId);
            var playerReservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using var organizerJson = await ReadDetailsAsync(client, organizerToken, fixture.MatchId);
            using var playerJson = await ReadDetailsAsync(client, playerToken, fixture.MatchId);
            var organizerRoot = organizerJson.RootElement;
            var playerRoot = playerJson.RootElement;

            Assert.True(organizerRoot.GetProperty("isOrganizer").GetBoolean());
            Assert.Equal(organizerReservationId, organizerRoot.GetProperty("myReservationId").GetGuid());
            Assert.Equal("Confirmed", organizerRoot.GetProperty("myReservationStatus").GetString());

            Assert.False(playerRoot.GetProperty("isOrganizer").GetBoolean());
            Assert.Equal(playerReservationId, playerRoot.GetProperty("myReservationId").GetGuid());
            Assert.Equal("Pending", playerRoot.GetProperty("myReservationStatus").GetString());
            Assert.Equal(JsonValueKind.Null, playerRoot.GetProperty("address").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static async Task<JsonDocument> ReadDetailsAsync(HttpClient client, string token, Guid matchId)
    {
        var (status, raw) = await GetDetailsAsync(client, token, matchId);
        Assert.Equal(HttpStatusCode.OK, status);
        return JsonDocument.Parse(raw);
    }

    /// <summary>Insere reserva direto no banco com <c>UpdatedAt</c> escolhido (histórico ordenado por UpdatedAt).</summary>
    private static async Task InsertReservationWithUpdatedAtAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status,
        DateTimeOffset updatedAt)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = status,
            CreatedAt = updatedAt,
            UpdatedAt = updatedAt,
        });
        await db.SaveChangesAsync();
    }
}
