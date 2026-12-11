using System.Globalization;
using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;
using static Fecha11.Api.Tests.Matches.MatchSeriesTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationConcurrencyTests;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Concorrência da edição/cancelamento de série (spec 0014, ADR 0016) contra
/// Postgres real. (a), (d) e (e) rodam requisições simultâneas sem trava externa
/// e exigem terminar dentro do prazo (sem deadlock) e estado coerente. (b) e (c)
/// usam o modelo de <c>ReviewVsMatchChangesConcurrencyTests</c>: uma conexão
/// externa segura <c>FOR NO KEY UPDATE</c> numa ocorrência, as requisições ficam
/// enfileiradas (confirmado em <c>pg_stat_activity</c>) e a trava é solta.
/// </summary>
public sealed class MatchSeriesConcurrencyTests
{
    private const string OccurrenceFullType = "https://fecha11.app/errors/occurrence-full";
    private const string OccurrenceClosedType = "https://fecha11.app/errors/occurrence-closed";
    private const string ConcurrentModificationType = "https://fecha11.app/errors/concurrent-modification";
    private const int SeriesSize = 4;
    private const int Rounds = 3;

    private static readonly TimeSpan Brasilia = TimeSpan.FromHours(-3);

    [Fact]
    public async Task Two_simultaneous_series_patches_with_reservations_on_different_dates_complete_without_deadlock_and_coherent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-pp-org");
        var playerEmail = UniqueEmail("ser-cc-pp-player");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);

            for (var round = 0; round < Rounds; round++)
            {
                var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
                var reservedA = series.Occurrences[1];
                var reservedB = series.Occurrences[2];
                Assert.Equal(HttpStatusCode.Created, (await ReserveAsync(client, series.MatchId, reservedA.Id, player.Token)).Status);
                Assert.Equal(HttpStatusCode.Created, (await ReserveAsync(client, series.MatchId, reservedB.Id, player.Token)).Status);

                var patchA = SeriesPatchBodyWith("A", "19:30", 90);
                var patchB = SeriesPatchBodyWith("B", "20:30", 60);
                var taskA = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), patchA, organizer.Token);
                var taskB = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), patchB, organizer.Token);

                // Sem deadlock: as duas completam dentro do prazo.
                using var responseA = await taskA.WaitAsync(TimeSpan.FromSeconds(60));
                using var responseB = await taskB.WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(HttpStatusCode.OK, responseA.StatusCode);
                Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);

                var description = (await ReadMatchAsync(factory, series.MatchId)).Description;
                Assert.Contains(description, new[] { "A", "B" });

                var occurrences = await ReadOccurrencesAsync(factory, series.MatchId);
                foreach (var occ in occurrences)
                {
                    await AssertInvariantAsync(factory, occ.Id);
                }

                // Datas com terceiro confirmado nunca mudam de horário, em nenhuma das duas edições.
                foreach (var reserved in new[] { reservedA, reservedB })
                {
                    var current = occurrences.Single(o => o.Id == reserved.Id);
                    Assert.Equal(reserved.StartsAt, current.StartsAt);
                }

                // Serialização: as datas elegíveis (sem reserva) recebem TODAS o mesmo horário e duração
                // da edição vencedora (descrição 'A' = 19:30/90 min; 'B' = 20:30/60 min). Gravações
                // intercaladas deixariam horários misturados entre as datas.
                var (expectedStart, expectedMinutes) = description == "A" ? ("19:30", 90) : ("20:30", 60);
                var eligible = occurrences.Where(o => o.Id != reservedA.Id && o.Id != reservedB.Id).ToList();
                Assert.Equal(SeriesSize - 2, eligible.Count);
                foreach (var occ in eligible)
                {
                    Assert.Equal(expectedStart, Hhmm(occ.StartsAt));
                    Assert.Equal(expectedMinutes, (occ.EndsAt - occ.StartsAt).TotalMinutes);
                }
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>
    /// Ordem 1 (aprovação entra na fila primeiro): a aprovação grava antes do cancelamento da série,
    /// então a reserva fica Confirmed numa data que o cancelamento fecha logo depois. Esse desfecho é
    /// aceito pela spec (P-6). A fila de tuplas do Postgres é FIFO, então a ordem é determinística.
    /// </summary>
    [Fact]
    public async Task Series_cancel_queued_behind_approval_of_one_date_keeps_the_confirmed_reservation_on_that_cancelled_date_p6()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-ap-org");
        var playerEmail = UniqueEmail("ser-cc-ap-player");

        try
        {
            // Jogador com data de nascimento (CreateActorAsync): a série tem faixa etária 18+, e sem ela a
            // aprovação, quando vence a corrida, falha com 422 birth-date-required em vez de 409 occurrence-closed.
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizerToken, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var reservationId = await AddReviewReservationAsync(factory, target.Id, player.UserId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, target.Id);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingApprove = PostReviewAsync(client, "approve", series.MatchId, target.Id, reservationId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);
            var pendingCancel = SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var approveResponse = await pendingApprove.WaitAsync(TimeSpan.FromSeconds(60));
            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            var approve = await ReadReviewOutcomeAsync(approveResponse);

            Assert.Equal(HttpStatusCode.OK, approve.Status);
            Assert.Equal("Confirmed", approve.ReservationStatus);
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, target.Id));
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, series.MatchId));

            var state = await AssertInvariantAsync(factory, target.Id);
            Assert.True(state.ConfirmedCount <= state.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>
    /// Ordem 2 (cancelamento da série entra na fila primeiro): o cancelamento fecha a data antes da
    /// aprovação; a aprovação, quando roda, vê a data cancelada e não grava nada.
    /// </summary>
    [Fact]
    public async Task Series_cancel_queued_first_makes_the_queued_approval_of_that_date_fail_with_occurrence_closed_and_reservation_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-cx-org");
        var playerEmail = UniqueEmail("ser-cc-cx-player");

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizerToken, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var reservationId = await AddReviewReservationAsync(factory, target.Id, player.UserId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, target.Id);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingCancel = SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);
            var pendingApprove = PostReviewAsync(client, "approve", series.MatchId, target.Id, reservationId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            using var approveResponse = await pendingApprove.WaitAsync(TimeSpan.FromSeconds(60));
            var approve = await ReadReviewOutcomeAsync(approveResponse);

            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(OccurrenceClosedType, approve.ProblemType);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, target.Id));
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);
            Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, series.MatchId));

            var state = await AssertInvariantAsync(factory, target.Id);
            Assert.True(state.ConfirmedCount <= state.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Editing_series_capacity_racing_a_reservation_of_the_same_date_stays_coherent_with_confirmed_count()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-cr-org");
        var playerEmail = UniqueEmail("ser-cc-cr-player");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, target.Id);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            // Capacidade 1 para todas as datas: se a reserva vencer, a edição não cabe nos 2 confirmados.
            var body = SeriesPatchBodyWith("Pelada da Quarta", "17:00", 120);
            body["totalCapacity"] = 1;
            body["minimumPlayers"] = 1;
            body["startTime"] = null;
            body["durationMinutes"] = null;

            var pendingReserve = PostReservationAsync(client, series.MatchId, target.Id, player.Token);
            var pendingPatch = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, organizer.Token);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var reserveResponse = await pendingReserve.WaitAsync(TimeSpan.FromSeconds(60));
            using var patchResponse = await pendingPatch.WaitAsync(TimeSpan.FromSeconds(60));
            var reserve = await ReadOutcomeAsync(reserveResponse);

            Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);
            var state = await AssertInvariantAsync(factory, target.Id);
            Assert.InRange(state.ConfirmedCount, 1, state.TotalCapacity);

            using var json = JsonDocument.Parse(await patchResponse.Content.ReadAsStringAsync());
            var targetResult = json.RootElement.GetProperty("results").EnumerateArray()
                .Single(r => r.GetProperty("occurrenceId").GetGuid() == target.Id);

            if (reserve.Status == HttpStatusCode.Created)
            {
                // Reserva venceu: a capacidade 1 não cabe nos 2 confirmados e a data fica de fora.
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Equal(10, state.TotalCapacity);
                Assert.Contains(
                    targetResult.GetProperty("skipped").EnumerateArray(),
                    s => s.GetProperty("reason").GetString() == SeriesSkipReasons.CapacityBelowConfirmed);
            }
            else
            {
                // Edição venceu: a reserva relê capacidade 1 sob a trava e encontra a vaga cheia.
                Assert.Equal(HttpStatusCode.Conflict, reserve.Status);
                Assert.Equal(OccurrenceFullType, reserve.ProblemType);
                Assert.Equal(1, state.TotalCapacity);
                Assert.Equal(1, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Series_patch_racing_cancel_of_one_date_completes_without_deadlock_and_ends_coherent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-pc-org");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);

            for (var round = 0; round < Rounds; round++)
            {
                var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
                var cancelled = series.Occurrences[0];

                var patchTask = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), PatchWithTimes("19:30", 90), organizer.Token);
                var cancelTask = SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, cancelled.Id) + "/cancel", null, organizer.Token);

                using var patchResponse = await patchTask.WaitAsync(TimeSpan.FromSeconds(60));
                using var cancelResponse = await cancelTask.WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);
                Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);

                Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, cancelled.Id));
                foreach (var occ in series.Occurrences.Skip(1))
                {
                    Assert.Equal(MatchOccurrenceStatus.Active, await ReadOccurrenceStatusAsync(factory, occ.Id));
                    await AssertInvariantAsync(factory, occ.Id);
                }

                Assert.Equal(MatchStatus.Active, await ReadMatchStatusAsync(factory, series.MatchId));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Series_patch_and_reservation_on_another_date_of_the_same_series_complete_without_deadlock()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-pr-org");
        var playerEmail = UniqueEmail("ser-cc-pr-player");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);

            for (var round = 0; round < Rounds; round++)
            {
                var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
                var reserved = series.Occurrences[3];

                var patchTask = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), PatchWithTimes("19:30", 90, capacity: 12), organizer.Token);
                var reserveTask = PostReservationAsync(client, series.MatchId, reserved.Id, player.Token);

                using var patchResponse = await patchTask.WaitAsync(TimeSpan.FromSeconds(60));
                using var reserveResponse = await reserveTask.WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);
                Assert.Equal(HttpStatusCode.Created, reserveResponse.StatusCode);

                foreach (var occ in series.Occurrences)
                {
                    await AssertInvariantAsync(factory, occ.Id);
                }
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>
    /// Endereço alterado por outra transação entre a pré-checagem e a trava. O PATCH envia o endereço
    /// ORIGINAL: a pré-checagem lê só o que já foi commitado, então não geocodifica; sob a trava relê o
    /// endereço alterado, não tem coordenadas para o endereço do corpo e responde 409
    /// <c>concurrent-modification</c>, sem gravar nada (o snapshot só muda pelo holder).
    /// </summary>
    [Fact]
    public async Task Series_patch_with_original_address_blocked_behind_external_address_change_returns_concurrent_modification_without_geocoding()
    {
        var geocoder = new CountingGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ser-cc-addr-org");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);
            var callsBefore = geocoder.Calls;
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, target.Id);
            var holderPid = await GetBackendPidAsync(holder, transaction);
            await UpdateMatchStreetAsync(holder, transaction, series.MatchId, "Outra");

            var pendingPatch = SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), SeriesPatchBodyWith("A", "19:30", 90), organizer.Token);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);

            await transaction.CommitAsync();

            using var response = await pendingPatch.WaitAsync(TimeSpan.FromSeconds(60));
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(ConcurrentModificationType, json.RootElement.GetProperty("type").GetString());
            Assert.Equal(callsBefore, geocoder.Calls);

            var after = await SnapshotAsync(factory, series.MatchId);
            Assert.Equal("Outra", after.Street);
            Assert.Equal(before with { Street = "Outra" }, after);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    /// <summary>Estado de uma partida comparável por igualdade (nome, descrição, endereço e datas/capacidade/status).</summary>
    internal sealed record MatchSnapshot(string Name, string? Description, string Street, string Occurrences);

    internal static async Task<MatchSnapshot> SnapshotAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        var location = await db.Set<MatchLocation>().AsNoTracking().SingleAsync(l => l.Id == matchId);
        var occurrences = await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.Id)
            .Select(o => new { o.Id, o.StartsAt, o.EndsAt, o.TotalCapacity, o.MinimumPlayers, o.Status })
            .ToListAsync();
        var occurrencesText = string.Join(";", occurrences.Select(o =>
            $"{o.Id}|{o.StartsAt:O}|{o.EndsAt:O}|{o.TotalCapacity}|{o.MinimumPlayers}|{o.Status}"));
        return new MatchSnapshot(match.Name, match.Description, location.AddressStreet, occurrencesText);
    }

    /// <summary>Altera a rua da partida na transação do holder, sem commit (o chamador decide).</summary>
    internal static async Task UpdateMatchStreetAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid matchId, string street)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE \"MatchLocations\" SET \"AddressStreet\" = @street WHERE \"Id\" = @id",
            connection,
            transaction);
        command.Parameters.AddWithValue("street", street);
        command.Parameters.AddWithValue("id", matchId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static string SeriesPath(Guid matchId) => $"{MatchesPath}/{matchId}/series";

    private static string SeriesCancelPath(Guid matchId) => $"{MatchesPath}/{matchId}/series/cancel";

    private static string OccurrencePath(Guid matchId, Guid occurrenceId) => $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}";

    private static string Hhmm(DateTimeOffset value) => value.ToOffset(Brasilia).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static Dictionary<string, object?> AutomaticSeriesBody()
    {
        var body = SeriesBody("Weekly", count: SeriesSize);
        body["approvalMode"] = "Automatic";
        return body;
    }

    /// <summary>Corpo completo da série (campos do Match + endereço de <c>ValidBody</c>), com a descrição informada.</summary>
    private static Dictionary<string, object?> SeriesPatchBodyWith(string description, string startTime, int durationMinutes) => new()
    {
        ["name"] = "Pelada da Quarta",
        ["description"] = description,
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = 18,
        ["maxAge"] = 45,
        ["isFree"] = false,
        ["pricePerParticipant"] = 20.50m,
        ["approvalMode"] = "Automatic",
        ["additionalInstructions"] = "Levar coletes",
        ["addressStreet"] = "Rua Augusta, 123",
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = "01305000",
        ["startTime"] = startTime,
        ["durationMinutes"] = durationMinutes,
    };

    /// <summary>Corpo com campos de ocorrência (hora/duração e capacidade) e aprovação automática.</summary>
    private static Dictionary<string, object?> PatchWithTimes(string startTime, int durationMinutes, int? capacity = null)
    {
        var body = SeriesPatchBodyWith("Pelada semanal", startTime, durationMinutes);
        if (capacity is { } value)
        {
            body["totalCapacity"] = value;
        }

        return body;
    }

    private static async Task<List<MatchOccurrence>> ReadOccurrencesAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.StartsAt)
            .ToListAsync();
    }

    private static async Task<Match> ReadMatchAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
    }

    private static async Task<MatchStatus> ReadMatchStatusAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.Status).SingleAsync();
    }

    private static async Task<MatchOccurrenceStatus> ReadOccurrenceStatusAsync(MatchTestFactory factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking().Where(o => o.Id == occurrenceId).Select(o => o.Status).SingleAsync();
    }
}
