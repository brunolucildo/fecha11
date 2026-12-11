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
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;
using static Fecha11.Api.Tests.Matches.MatchSeriesConcurrencyTests;
using static Fecha11.Api.Tests.Matches.MatchSeriesTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationConcurrencyTests;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Concorrência da spec 0014 contra Postgres real (modelo de
/// <c>ReviewVsMatchChangesConcurrencyTests</c>): uma conexão externa segura
/// <c>FOR NO KEY UPDATE</c> numa ocorrência, as requisições concorrentes ficam
/// enfileiradas (confirmado em <c>pg_stat_activity</c>) e a trava é solta.
/// Qualquer ordem final é aceita desde que o estado seja coerente.
/// </summary>
public sealed class MatchOccurrenceConcurrencyTests
{
    private const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    private const string CapacityBelowConfirmedType = "https://fecha11.app/errors/capacity-below-confirmed";
    private const string OccurrenceCancelledType = "https://fecha11.app/errors/occurrence-cancelled";
    private const string OccurrenceFullType = "https://fecha11.app/errors/occurrence-full";
    private const string ConcurrentModificationType = "https://fecha11.app/errors/concurrent-modification";
    private const int SeriesSize = 4;

    [Fact]
    public async Task Reserve_racing_occurrence_edit_yields_a_coherent_state_and_never_exceeds_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-res-org");
        var playerEmail = UniqueEmail("occ-cc-res-player");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);

            // Partida única automática, capacidade 2, 1 confirmado (organizador).
            var fixture = await InsertOccurrenceAsync(factory, organizer.UserId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic);
            var start = FutureStart();
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingReserve = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, player.Token);
            var pendingEdit = SendAsync(
                client,
                HttpMethod.Patch,
                $"{MatchesPath}/{fixture.MatchId}/occurrences/{fixture.OccurrenceId}",
                OccurrenceBodyFor(start, totalCapacity: 1),
                organizer.Token);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var reserveResponse = await pendingReserve.WaitAsync(TimeSpan.FromSeconds(60));
            using var editResponse = await pendingEdit.WaitAsync(TimeSpan.FromSeconds(60));
            var reserve = await ReadOutcomeAsync(reserveResponse);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);

            Assert.True(editResponse.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"Edição devolveu {(int)editResponse.StatusCode}.");
            Assert.True(reserve.Status is HttpStatusCode.Created or HttpStatusCode.Conflict, $"Reserva devolveu {(int)reserve.Status}.");
            Assert.InRange(state.ConfirmedCount, 1, state.TotalCapacity);

            if (reserve.Status == HttpStatusCode.Created)
            {
                // Reserva venceu: a edição para capacidade 1 não cabe nos 2 confirmados.
                Assert.Equal(HttpStatusCode.Conflict, editResponse.StatusCode);
                Assert.Equal(CapacityBelowConfirmedType, await ReadProblemTypeAsync(editResponse));
                Assert.Equal(2, state.TotalCapacity);
                Assert.Equal(2, state.ConfirmedCount);
            }
            else
            {
                // Edição venceu: a reserva relê a capacidade 1 sob a trava e encontra a vaga cheia.
                Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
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

    /// <summary>
    /// Ordem 1 (aprovação entra na fila primeiro): a aprovação grava antes do cancelamento e a reserva
    /// fica Confirmed numa ocorrência cancelada logo depois (P-6, aceito pela spec). A fila de tuplas do
    /// Postgres é FIFO, então a ordem é determinística.
    /// </summary>
    [Fact]
    public async Task Cancel_occurrence_queued_behind_approval_keeps_the_confirmed_reservation_on_that_cancelled_date_p6()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-ap-org");
        var playerEmail = UniqueEmail("occ-cc-ap-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingApprove = PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);
            var pendingCancel = SendAsync(client, HttpMethod.Post, OccurrencePath(fixture.MatchId, fixture.OccurrenceId) + "/cancel", null, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var approveResponse = await pendingApprove.WaitAsync(TimeSpan.FromSeconds(60));
            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            var approve = await ReadReviewOutcomeAsync(approveResponse);

            Assert.Equal(HttpStatusCode.OK, approve.Status);
            Assert.Equal("Confirmed", approve.ReservationStatus);
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, fixture.OccurrenceId));
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.True(state.ConfirmedCount <= state.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>
    /// Ordem 2 (cancelamento entra na fila primeiro): a ocorrência fecha antes; a aprovação enfileirada
    /// vê a ocorrência cancelada e não grava nada.
    /// </summary>
    [Fact]
    public async Task Cancel_occurrence_queued_first_makes_the_queued_approval_fail_with_occurrence_closed_and_reservation_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-cx-org");
        var playerEmail = UniqueEmail("occ-cc-cx-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingCancel = SendAsync(client, HttpMethod.Post, OccurrencePath(fixture.MatchId, fixture.OccurrenceId) + "/cancel", null, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);
            var pendingApprove = PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            using var approveResponse = await pendingApprove.WaitAsync(TimeSpan.FromSeconds(60));
            var approve = await ReadReviewOutcomeAsync(approveResponse);

            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, approve.Status);
            Assert.Equal(OccurrenceClosedType, approve.ProblemType);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, fixture.OccurrenceId));
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, reservationId)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.True(state.ConfirmedCount <= state.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>
    /// PATCH legado de partida única (<c>PATCH /matches/{id}</c>) com o endereço ORIGINAL, bloqueado atrás
    /// de uma troca de endereço ainda não commitada. A pré-checagem não vê a troca e não geocodifica; sob
    /// a trava vê o endereço alterado e responde 409 <c>concurrent-modification</c>, com rollback.
    /// </summary>
    [Fact]
    public async Task Legacy_match_patch_with_original_address_blocked_behind_external_address_change_returns_concurrent_modification_without_geocoding()
    {
        var geocoder = new CountingGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-addr-org");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            using var created = await PostMatchAsync(client, ValidBody(), organizer.Token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();

            Guid occurrenceId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                occurrenceId = await db.Set<MatchOccurrence>().Where(o => o.MatchId == matchId).Select(o => o.Id).SingleAsync();
            }

            var before = await SnapshotAsync(factory, matchId);
            var callsBefore = geocoder.Calls;
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, occurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);
            await UpdateMatchStreetAsync(holder, transaction, matchId, "Outra");

            // Corpo com o endereço original (ValidBody), igual ao criado.
            var pendingPatch = SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", ValidBody(), organizer.Token);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 1, holderPid: holderPid);

            await transaction.CommitAsync();

            using var response = await pendingPatch.WaitAsync(TimeSpan.FromSeconds(60));
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(ConcurrentModificationType, json.RootElement.GetProperty("type").GetString());
            Assert.Equal(callsBefore, geocoder.Calls);

            var after = await SnapshotAsync(factory, matchId);
            Assert.Equal("Outra", after.Street);
            Assert.Equal(before with { Street = "Outra" }, after);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Cancelling_the_two_last_active_dates_in_parallel_cancels_the_match_every_time()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-last2-org");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var connectionString = GetConnectionString(factory);

            // Repetições: a corrida é a mesma a cada rodada; sem a trava de partida inteira, uma das
            // duas transações leria a outra ainda Active e a partida ficaria Active.
            for (var round = 0; round < 3; round++)
            {
                var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
                var earlier = series.Occurrences.Take(SeriesSize - 2).ToList();
                var lastTwo = series.Occurrences.Skip(SeriesSize - 2).ToList();

                foreach (var occ in earlier)
                {
                    using var cancel = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, occ.Id) + "/cancel", null, organizer.Token);
                    Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
                }

                await using var holder = new NpgsqlConnection(connectionString);
                await holder.OpenAsync();
                await using var transaction = await holder.BeginTransactionAsync();
                await LockOccurrenceRowAsync(holder, transaction, lastTwo[1].Id);
                var holderPid = await GetBackendPidAsync(holder, transaction);

                var pendingA = SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, lastTwo[0].Id) + "/cancel", null, organizer.Token);
                var pendingB = SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, lastTwo[1].Id) + "/cancel", null, organizer.Token);
                await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

                await transaction.CommitAsync();

                using var responseA = await pendingA.WaitAsync(TimeSpan.FromSeconds(60));
                using var responseB = await pendingB.WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(HttpStatusCode.OK, responseA.StatusCode);
                Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);

                Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, series.MatchId));
                foreach (var occ in series.Occurrences)
                {
                    Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, occ.Id));
                }
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Cancelling_one_date_and_reserving_another_date_of_the_same_series_in_parallel_completes_without_deadlock()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("occ-cc-dl-org");
        var playerEmail = UniqueEmail("occ-cc-dl-player");

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            for (var round = 0; round < 3; round++)
            {
                // Série nova a cada rodada: o jogador só pode reservar cada data uma vez.
                var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBodyFor(SeriesSize));
                var cancelled = series.Occurrences[0];
                var reserved = series.Occurrences[1];

                var cancelTask = SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, cancelled.Id) + "/cancel", null, organizer.Token);
                var reserveTask = PostReservationAsync(client, series.MatchId, reserved.Id, player.Token);

                // Sem deadlock: as duas completam dentro do prazo.
                using var cancelResponse = await cancelTask.WaitAsync(TimeSpan.FromSeconds(60));
                using var reserveResponse = await reserveTask.WaitAsync(TimeSpan.FromSeconds(60));

                Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
                Assert.True(reserveResponse.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"Reserva devolveu {(int)reserveResponse.StatusCode}.");
                Assert.DoesNotContain((int)reserveResponse.StatusCode, Enumerable.Range(500, 100));

                Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, cancelled.Id));
                Assert.Equal(MatchOccurrenceStatus.Active, await ReadOccurrenceStatusAsync(factory, reserved.Id));
                await AssertInvariantAsync(factory, reserved.Id);
            }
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

    private static string OccurrencePath(Guid matchId, Guid occurrenceId) => $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}";

    private static Dictionary<string, object?> OccurrenceBodyFor(DateTimeOffset startsAt, int totalCapacity) => new()
    {
        ["startsAt"] = startsAt,
        ["endsAt"] = startsAt.AddHours(2),
        ["totalCapacity"] = totalCapacity,
        ["minimumPlayers"] = 1,
    };

    private static Dictionary<string, object?> AutomaticSeriesBodyFor(int count)
    {
        var body = SeriesBody("Weekly", count: count);
        body["approvalMode"] = "Automatic";
        return body;
    }

    private static async Task<string?> ReadProblemTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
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
