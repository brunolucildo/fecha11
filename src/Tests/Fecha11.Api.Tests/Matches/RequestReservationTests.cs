using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>Constantes e helpers compartilhados pelos testes de solicitação de reserva (spec 0010, fatia 1b).</summary>
internal static class ReservationTestSupport
{
    internal const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    internal const string OccurrenceClosedType = "https://fecha11.app/errors/occurrence-closed";
    internal const string AlreadyReservedType = "https://fecha11.app/errors/already-reserved";
    internal const string OccurrenceFullType = "https://fecha11.app/errors/occurrence-full";
    internal const string AgeNotAllowedType = "https://fecha11.app/errors/age-not-allowed";
    internal const string BirthDateRequiredType = "https://fecha11.app/errors/birth-date-required";

    internal sealed record Fixture(Guid MatchId, Guid OccurrenceId);

    internal sealed record Outcome(HttpStatusCode Status, string? ProblemType, string? ReservationStatus, Guid? ReservationId);

    internal sealed record OccurrenceState(int TotalCapacity, int ConfirmedCount, IReadOnlyList<MatchReservationStatus> Statuses);

    internal static string ReservationsPath(Guid matchId, Guid occurrenceId) =>
        $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/reservations";

    /// <summary>
    /// Ocorrência inserida direto no banco, já com a reserva Confirmed do
    /// organizador e <c>ConfirmedCount = 1</c> (padrão <c>InsertFixtureAsync</c>).
    /// </summary>
    internal static async Task<Fixture> InsertOccurrenceAsync(
        WebApplicationFactory<Program> factory,
        Guid organizerId,
        int totalCapacity,
        MatchApprovalMode approvalMode = MatchApprovalMode.Manual,
        int? minAge = null,
        int? maxAge = null,
        MatchStatus matchStatus = MatchStatus.Active,
        MatchOccurrenceStatus occurrenceStatus = MatchOccurrenceStatus.Active,
        DateTimeOffset? startsAt = null)
    {
        var start = startsAt ?? FutureStart();
        var now = DateTimeOffset.UtcNow;

        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Fixture solicitação 0010",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            ApprovalMode = approvalMode,
            MinAge = minAge,
            MaxAge = maxAge,
            Status = matchStatus,
            CreatedAt = now,
        };

        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = start,
            EndsAt = start.AddHours(2),
            TotalCapacity = totalCapacity,
            MinimumPlayers = 1,
            ConfirmedCount = 1,
            Status = occurrenceStatus,
        };

        var organizerReservation = new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrence.Id,
            UserId = organizerId,
            Status = MatchReservationStatus.Confirmed,
            CreatedAt = now,
            UpdatedAt = now,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(occurrence);
        db.Set<MatchReservation>().Add(organizerReservation);
        await db.SaveChangesAsync();

        return new Fixture(match.Id, occurrence.Id);
    }

    internal static async Task AddReservationAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status)
    {
        var now = DateTimeOffset.UtcNow;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    internal static async Task SetBirthDateAsync(WebApplicationFactory<Program> factory, Guid userId, DateOnly? birthDate)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<UserProfile>()
            .Where(profile => profile.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(profile => profile.BirthDate, birthDate));
    }

    internal static Task<HttpResponseMessage> PostReservationAsync(
        HttpClient client,
        Guid matchId,
        Guid occurrenceId,
        string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, ReservationsPath(matchId, occurrenceId));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static async Task<Outcome> ReadOutcomeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return new Outcome(response.StatusCode, null, null, null);
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        if (root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        {
            return new Outcome(response.StatusCode, type.GetString(), null, null);
        }

        var reservationId = root.GetProperty("reservationId").GetGuid();
        var status = root.GetProperty("status").GetString();
        return new Outcome(response.StatusCode, null, status, reservationId);
    }

    internal static async Task<OccurrenceState> ReadStateAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var occurrence = await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .SingleAsync(o => o.Id == occurrenceId);

        var statuses = await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.OccurrenceId == occurrenceId)
            .Select(r => r.Status)
            .ToListAsync();

        return new OccurrenceState(occurrence.TotalCapacity, occurrence.ConfirmedCount, statuses);
    }

    /// <summary>Invariante R14/R8: <c>ConfirmedCount</c> = nº de reservas Confirmed, e nunca acima da capacidade.</summary>
    internal static async Task<OccurrenceState> AssertInvariantAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        var state = await ReadStateAsync(factory, occurrenceId);
        var confirmedRows = state.Statuses.Count(s => s == MatchReservationStatus.Confirmed);

        Assert.Equal(confirmedRows, state.ConfirmedCount);
        Assert.InRange(state.ConfirmedCount, 0, state.TotalCapacity);
        return state;
    }

    internal static async Task<IReadOnlyList<MatchReservationStatus>> ReadUserStatusesAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
            .Select(r => r.Status)
            .ToListAsync();
    }
}

/// <summary>
/// Integração de <c>POST /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations</c>
/// (spec 0010, R1–R7) contra Postgres real. Cada teste confere linhas em
/// <c>MatchReservations</c> e <c>ConfirmedCount</c> no banco.
/// </summary>
public sealed class RequestReservationTests
{
    [Fact]
    public async Task Automatic_with_free_seat_returns_201_confirmed_and_consumes_one_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-auto-org");
        var playerEmail = UniqueEmail("req-auto-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);
            Assert.NotNull(outcome.ReservationId);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Manual_returns_201_pending_and_does_not_consume_a_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-manual-org");
        var playerEmail = UniqueEmail("req-manual-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Pending", outcome.ReservationStatus);

            // Pendente não consome vaga: ConfirmedCount continua 1 (só o organizador).
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Equal(MatchReservationStatus.Pending, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId)));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Automatic_full_returns_409_occurrence_full_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-full-org");
        var playerEmail = UniqueEmail("req-full-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            // Capacidade 1 já ocupada pelo organizador.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceFullType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Single(state.Statuses); // só a do organizador
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Manual_full_capacity_still_accepts_pending_request()
    {
        // Manual não consome vaga, então a lotação não bloqueia a solicitação (R6 vale só no automático).
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-manual-full-org");
        var playerEmail = UniqueEmail("req-manual-full-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Pending", outcome.ReservationStatus);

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
    public async Task Same_user_twice_returns_409_already_reserved_and_keeps_one_row()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-dup-org");
        var playerEmail = UniqueEmail("req-dup-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            var first = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, first.Status);

            var second = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Conflict, second.Status);
            Assert.Equal(AlreadyReservedType, second.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount); // organizador + uma reserva do jogador, sem dobrar
            Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Organizer_requesting_own_occurrence_returns_409_already_reserved()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-org-self");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken));
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(AlreadyReservedType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Single(state.Statuses);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task New_request_after_cancelled_reservation_is_allowed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-recancel-org");
        var playerEmail = UniqueEmail("req-recancel-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            await AddReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Cancelled);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            var playerStatuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId);
            Assert.Equal(2, playerStatuses.Count);
            Assert.Equal(1, playerStatuses.Count(s => s == MatchReservationStatus.Cancelled));
            Assert.Equal(1, playerStatuses.Count(s => s == MatchReservationStatus.Confirmed));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Age_outside_range_returns_422_age_not_allowed_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-age-org");
        var playerEmail = UniqueEmail("req-age-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            await SetBirthDateAsync(factory, playerId, DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-40)));
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, minAge: 18, maxAge: 30);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, outcome.Status);
            Assert.Equal(AgeNotAllowedType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Age_inside_range_is_accepted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-agein-org");
        var playerEmail = UniqueEmail("req-agein-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            await SetBirthDateAsync(factory, playerId, DateOnly.FromDateTime(DateTime.UtcNow.AddYears(-25)));
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, minAge: 18, maxAge: 30);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);

            await AssertInvariantAsync(factory, fixture.OccurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Limited_match_without_birth_date_returns_422_birth_date_required()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-bd-org");
        var playerEmail = UniqueEmail("req-bd-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, minAge: 18);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, outcome.Status);
            Assert.Equal(BirthDateRequiredType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Unlimited_match_without_birth_date_is_accepted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-nobd-org");
        var playerEmail = UniqueEmail("req-nobd-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Cancelled_match_returns_409_occurrence_closed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-mcan-org");
        var playerEmail = UniqueEmail("req-mcan-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, matchStatus: MatchStatus.Cancelled);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Cancelled_occurrence_returns_409_occurrence_closed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-ocan-org");
        var playerEmail = UniqueEmail("req-ocan-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual, occurrenceStatus: MatchOccurrenceStatus.Cancelled);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);

            await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Already_started_occurrence_returns_409_occurrence_closed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-started-org");
        var playerEmail = UniqueEmail("req-started-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 5,
                approvalMode: MatchApprovalMode.Automatic,
                startsAt: DateTimeOffset.UtcNow.AddHours(-1));

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.Conflict, outcome.Status);
            Assert.Equal(OccurrenceClosedType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Swapped_ids_return_404_match_not_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-404-org");
        var playerEmail = UniqueEmail("req-404-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixtureA = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            var fixtureB = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            // Ocorrência da partida A informada com o id da partida B.
            var swapped = await ReadOutcomeAsync(await PostReservationAsync(client, fixtureB.MatchId, fixtureA.OccurrenceId, playerToken));
            Assert.Equal(HttpStatusCode.NotFound, swapped.Status);
            Assert.Equal(MatchNotFoundType, swapped.ProblemType);

            // Ids inexistentes.
            var unknown = await ReadOutcomeAsync(await PostReservationAsync(client, Guid.NewGuid(), Guid.NewGuid(), playerToken));
            Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
            Assert.Equal(MatchNotFoundType, unknown.ProblemType);

            // Nada foi gravado nas duas ocorrências.
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixtureA.OccurrenceId)).ConfirmedCount);
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixtureB.OccurrenceId)).ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixtureA.OccurrenceId, playerId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Request_without_token_returns_401_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-401-org");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            using var response = await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, token: null);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Unverified_user_returns_403_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("req-403-org");
        var unverifiedEmail = UniqueEmail("req-403-unverified");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var token = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, token));
            Assert.Equal(HttpStatusCode.Forbidden, outcome.Status);
            Assert.Equal(EmailNotVerifiedType, outcome.ProblemType);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, unverifiedId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }
}
