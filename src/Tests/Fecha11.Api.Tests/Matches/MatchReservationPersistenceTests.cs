using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Text.Json;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1a da spec 0010 (`.plans/0010-reservation-request-auto-approval-capacity-plan.md`):
/// persistência de <c>MatchReservation</c>, <c>ConfirmedCount</c>/<c>ExternalConfirmedCount</c> com <c>CHECK</c> da soma,
/// índice único parcial de reserva ativa e backfill (R12, R14) contra Postgres real.
/// </summary>
public sealed class MatchReservationPersistenceTests
{
    private const string CapacityCheck = MatchOccurrenceConfiguration.CapacityCheckName;
    private const string ActiveReservationIndex = MatchReservationConfiguration.ActiveReservationIndexName;

    // ---------------------------------------------------------------------
    // (a) Criar partida → exatamente 1 reserva Confirmed do organizador e
    // ConfirmedCount = 1 (R12).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Creating_match_persists_exactly_one_confirmed_organizer_reservation_and_count_one()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reservation-create");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);
            Assert.Equal(1, occurrence.ConfirmedCount);

            var reservations = await db.Set<MatchReservation>()
                .AsNoTracking()
                .Where(r => r.OccurrenceId == occurrence.Id)
                .ToListAsync();

            var reservation = Assert.Single(reservations);
            Assert.Equal(userId, reservation.UserId);
            Assert.Equal(MatchReservationStatus.Confirmed, reservation.Status);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (b) CHECK da capacidade (ConfirmedCount + ExternalConfirmedCount <= TotalCapacity), via SQL direto (23514).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Check_rejects_confirmed_count_below_zero_and_above_total_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reservation-check");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var occurrenceId = await InsertOccurrenceAsync(factory, userId, totalCapacity: 10);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var below = await ExpectPostgresErrorAsync(() => db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ConfirmedCount\" = -1 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal("23514", below.SqlState);
            Assert.Equal(CapacityCheck, below.ConstraintName);

            var above = await ExpectPostgresErrorAsync(() => db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ConfirmedCount\" = 11 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal("23514", above.SqlState);
            Assert.Equal(CapacityCheck, above.ConstraintName);

            // Bordas válidas (0 e TotalCapacity) continuam aceitas.
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ConfirmedCount\" = 0 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ConfirmedCount\" = 10 WHERE \"Id\" = {occurrenceId}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Check_rejects_sum_of_confirmed_and_external_above_total_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reservation-check-sum");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var occurrenceId = await InsertOccurrenceAsync(factory, userId, totalCapacity: 10);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            // A fixture nasce com ConfirmedCount = 0: externos 11 > capacidade 10.
            var overExternal = await ExpectPostgresErrorAsync(() => db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ExternalConfirmedCount\" = 11 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal("23514", overExternal.SqlState);
            Assert.Equal(CapacityCheck, overExternal.ConstraintName);

            var negative = await ExpectPostgresErrorAsync(() => db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ExternalConfirmedCount\" = -1 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal("23514", negative.SqlState);
            Assert.Equal(CapacityCheck, negative.ConstraintName);

            // Borda válida: 0 + 10 = 10.
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ExternalConfirmedCount\" = 10 WHERE \"Id\" = {occurrenceId}"));

            // A soma é o que vale: confirmados 1 + externos 10 = 11 > 10.
            var overSum = await ExpectPostgresErrorAsync(() => db.Database.ExecuteSqlAsync(
                $"UPDATE \"MatchOccurrences\" SET \"ConfirmedCount\" = 1 WHERE \"Id\" = {occurrenceId}"));
            Assert.Equal("23514", overSum.SqlState);
            Assert.Equal(CapacityCheck, overSum.ConstraintName);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (c) Índice único parcial: segunda reserva ativa (Pending/Confirmed) do
    // mesmo usuário na mesma ocorrência → 23505 com o nome do índice; depois
    // de a anterior virar Cancelled, nova reserva ativa é permitida.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Partial_unique_index_blocks_second_active_reservation_and_allows_after_cancelled()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reservation-index");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var occurrenceId = await InsertOccurrenceAsync(factory, userId, totalCapacity: 10);

            await AddReservationAsync(factory, occurrenceId, userId, MatchReservationStatus.Pending);

            var duplicate = await ExpectPostgresErrorAsync(() =>
                AddReservationAsync(factory, occurrenceId, userId, MatchReservationStatus.Pending));
            Assert.Equal("23505", duplicate.SqlState);
            Assert.Equal(ActiveReservationIndex, duplicate.ConstraintName);

            // Cancelada não bloqueia: a anterior sai do conjunto ativo.
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchReservation>()
                    .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, MatchReservationStatus.Cancelled));
            }

            await AddReservationAsync(factory, occurrenceId, userId, MatchReservationStatus.Pending);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var statuses = await verifyDb.Set<MatchReservation>()
                .AsNoTracking()
                .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
                .Select(r => r.Status)
                .ToListAsync();

            Assert.Equal(2, statuses.Count);
            Assert.Equal(1, statuses.Count(s => s == MatchReservationStatus.Cancelled));
            Assert.Equal(1, statuses.Count(s => s == MatchReservationStatus.Pending));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (d) Backfill: fixtures sem reserva do organizador → SQL da constante
    // executado 2x → 1 reserva Confirmed por organizador e contador correto.
    // Inclui ocorrência que já tinha a reserva (contador desatualizado): não
    // pode duplicar, só recalcular.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Backfill_creates_one_organizer_reservation_per_occurrence_and_is_idempotent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("reservation-backfill");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);

            // Ocorrência antiga: sem nenhuma reserva (contador 0).
            var withoutReservation = await InsertOccurrenceAsync(factory, userId, totalCapacity: 10);

            // Ocorrência que já tem a reserva do organizador, mas contador stale (0).
            var withReservation = await InsertOccurrenceAsync(factory, userId, totalCapacity: 10);
            await AddReservationAsync(factory, withReservation, userId, MatchReservationStatus.Confirmed);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Database.ExecuteSqlRawAsync(MatchReservationBackfill.Sql);
            }

            await AssertOrganizerBackfillStateAsync(factory, userId, withoutReservation, withReservation);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Database.ExecuteSqlRawAsync(MatchReservationBackfill.Sql);
            }

            // Segunda execução: nada muda (idempotente).
            await AssertOrganizerBackfillStateAsync(factory, userId, withoutReservation, withReservation);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (e) Invariante R14: ConfirmedCount = contagem real de reservas Confirmed.
    // Pending não conta; após virar Confirmed e rodar a recalculação, conta.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Confirmed_count_equals_real_number_of_confirmed_reservations()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var emailOrganizer = UniqueEmail("reservation-invariant-org");
        var emailPlayer = UniqueEmail("reservation-invariant-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, emailOrganizer);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, emailPlayer);

            using var response = await PostMatchAsync(client, ValidBody(), organizerToken);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();

            Guid occurrenceId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                occurrenceId = (await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId)).Id;
            }

            await AddReservationAsync(factory, occurrenceId, playerId, MatchReservationStatus.Pending);
            await RunBackfillAsync(factory);

            // Pending não entra na contagem.
            await AssertConfirmedInvariantAsync(factory, occurrenceId, expected: 1);

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchReservation>()
                    .Where(r => r.OccurrenceId == occurrenceId && r.UserId == playerId)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, MatchReservationStatus.Confirmed));
            }

            await RunBackfillAsync(factory);
            await AssertConfirmedInvariantAsync(factory, occurrenceId, expected: 2);
        }
        finally
        {
            await CleanupAsync(factory, emailOrganizer);
            await CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>
    /// Insere Match + Location + MatchOccurrence direto no banco, sem reserva
    /// (ConfirmedCount = 0). Mesmo padrão de <c>MatchListingTests.InsertFixtureAsync</c>.
    /// </summary>
    private static async Task<Guid> InsertOccurrenceAsync(MatchTestFactory factory, Guid organizerId, int totalCapacity)
    {
        var startsAt = FutureStart();
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Fixture reservas 0010",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = totalCapacity,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return occurrence.Id;
    }

    private static async Task AddReservationAsync(
        MatchTestFactory factory,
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

    private static async Task RunBackfillAsync(MatchTestFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Database.ExecuteSqlRawAsync(MatchReservationBackfill.Sql);
    }

    private static async Task AssertOrganizerBackfillStateAsync(
        MatchTestFactory factory,
        Guid organizerId,
        Guid withoutReservation,
        Guid withReservation)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        foreach (var occurrenceId in new[] { withoutReservation, withReservation })
        {
            var organizerReservations = await db.Set<MatchReservation>()
                .AsNoTracking()
                .Where(r => r.OccurrenceId == occurrenceId && r.UserId == organizerId)
                .ToListAsync();

            var reservation = Assert.Single(organizerReservations);
            Assert.Equal(MatchReservationStatus.Confirmed, reservation.Status);

            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == occurrenceId);
            Assert.Equal(1, occurrence.ConfirmedCount);
        }
    }

    private static async Task AssertConfirmedInvariantAsync(MatchTestFactory factory, Guid occurrenceId, int expected)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == occurrenceId);
        var realConfirmed = await db.Set<MatchReservation>()
            .AsNoTracking()
            .CountAsync(r => r.OccurrenceId == occurrenceId && r.Status == MatchReservationStatus.Confirmed);

        Assert.Equal(expected, realConfirmed);
        Assert.Equal(realConfirmed, occurrence.ConfirmedCount);
    }

    /// <summary>
    /// Procura <see cref="PostgresException"/> na cadeia de exceções (EF pode
    /// embrulhar a exceção do Npgsql em <c>DbUpdateException</c>).
    /// </summary>
    private static async Task<PostgresException> ExpectPostgresErrorAsync(Func<Task> action)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(action);
        return FindPostgresException(error)
            ?? throw new InvalidOperationException(
                $"Esperava PostgresException na cadeia; veio {error.GetType().FullName}: {error.Message}");
    }

    private static PostgresException? FindPostgresException(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}
