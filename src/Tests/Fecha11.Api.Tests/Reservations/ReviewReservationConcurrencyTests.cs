using System.Net;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Concorrência real de aprovação/rejeição (spec 0011, R9) contra Postgres real.
/// Usuários criados uma vez por teste; ocorrências e reservas inseridas direto
/// no banco; disparo simultâneo com barreira. Cada rodada confere linhas em
/// <c>MatchReservations</c> e <c>ConfirmedCount</c>.
/// </summary>
public sealed class ReviewReservationConcurrencyTests
{
    private const int Repetitions = 20;

    [Fact]
    public async Task Two_approvals_for_last_seat_yield_exactly_one_confirmed_and_one_full_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rc-last-org");
        var emailA = UniqueEmail("rc-last-a");
        var emailB = UniqueEmail("rc-last-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, _) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await CreateVerifiedUserAsync(factory, client, emailB);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                // Capacidade 2 com o organizador dentro: uma vaga livre por rodada.
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
                var reservationA = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Pending);
                var reservationB = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Pending);

                var outcomes = await FireSimultaneouslyAsync(client,
                [
                    new ReviewRequest("approve", fixture.MatchId, fixture.OccurrenceId, reservationA, organizerToken),
                    new ReviewRequest("approve", fixture.MatchId, fixture.OccurrenceId, reservationB, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Confirmed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Equal(1, state.Statuses.Count(s => s == MatchReservationStatus.Pending));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Same_reservation_approved_twice_simultaneously_yields_one_200_and_one_not_pending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rc-same-org");
        var playerEmail = UniqueEmail("rc-same-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

                var outcomes = await FireSimultaneouslyAsync(client,
                [
                    new ReviewRequest("approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                    new ReviewRequest("approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Confirmed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == ReservationNotPendingType));

                Assert.Equal(MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, reservationId)).Status);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approve_racing_reject_on_same_reservation_yields_one_winner_and_keeps_invariant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rc-race-org");
        var playerEmail = UniqueEmail("rc-race-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

                var outcomes = await FireSimultaneouslyAsync(client,
                [
                    new ReviewRequest("approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                    new ReviewRequest("reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);

                // Exatamente um vence; o outro vê o estado já decidido (409 reservation-not-pending).
                var winners = outcomes.Where(o => o.Status == HttpStatusCode.OK).ToArray();
                var losers = outcomes.Where(o => o.Status == HttpStatusCode.Conflict).ToArray();
                Assert.Single(winners);
                Assert.Single(losers);
                Assert.Equal(ReservationNotPendingType, losers[0].ProblemType);

                var finalStatus = (await ReadRowAsync(factory, reservationId)).Status;
                Assert.Equal(winners[0].ReservationStatus, finalStatus.ToString());

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                var expectedCount = finalStatus == MatchReservationStatus.Confirmed ? 2 : 1;
                Assert.Equal(expectedCount, state.ConfirmedCount);
                Assert.InRange(state.ConfirmedCount, 0, state.TotalCapacity);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Determinístico: a conexão externa segura a trava da ocorrência
    // (FOR NO KEY UPDATE). As duas aprovações chegam e ficam bloqueadas
    // (confirmado em pg_stat_activity). Ao soltar a trava, exatamente uma
    // vence a última vaga e a outra vê occurrence-full.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_approvals_queued_behind_external_lock_are_serialized_into_one_confirmed_and_one_full()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rc-queue-org");
        var emailA = UniqueEmail("rc-queue-a");
        var emailB = UniqueEmail("rc-queue-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, _) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await CreateVerifiedUserAsync(factory, client, emailB);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationA = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Pending);
            var reservationB = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingA = PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationA, organizerToken);
            var pendingB = PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationB, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            // Solta a trava sem alterar nada.
            await transaction.CommitAsync();

            using var responseA = await pendingA.WaitAsync(TimeSpan.FromSeconds(60));
            using var responseB = await pendingB.WaitAsync(TimeSpan.FromSeconds(60));
            var outcomes = new[] { await ReadReviewOutcomeAsync(responseA), await ReadReviewOutcomeAsync(responseB) };

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Confirmed"));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(1, state.Statuses.Count(s => s == MatchReservationStatus.Pending));
            Assert.Equal(2, state.Statuses.Count(s => s == MatchReservationStatus.Confirmed));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    private static async Task<IReadOnlyList<ReviewReservationTestSupport.ReviewOutcome>> FireSimultaneouslyAsync(
        HttpClient client,
        IReadOnlyList<ReviewRequest> requests)
    {
        var ready = 0;
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = requests.Select(request => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == requests.Count)
            {
                allReady.TrySetResult();
            }

            await release.Task;
            using var response = await PostReviewAsync(
                client,
                request.Action,
                request.MatchId,
                request.OccurrenceId,
                request.ReservationId,
                request.Token);
            return await ReadReviewOutcomeAsync(response);
        })).ToArray();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));
    }

    internal static string GetConnectionString(WebApplicationFactory<Program> factory)
    {
        // Lê a configuração (com senha), como em RequestReservationConcurrencyTests.
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        return configuration.GetConnectionString("Fecha11Db")
            ?? throw new InvalidOperationException("ConnectionStrings:Fecha11Db não configurada para o teste.");
    }

    internal static async Task LockOccurrenceRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid occurrenceId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT \"Id\" FROM \"MatchOccurrences\" WHERE \"Id\" = @id FOR NO KEY UPDATE",
            connection,
            transaction);
        command.Parameters.AddWithValue("id", occurrenceId);
        Assert.NotNull(await command.ExecuteScalarAsync());
    }

    internal static async Task WaitUntilBlockedOnOccurrenceLockAsync(
        string connectionString,
        int minimumWaiting,
        int holderPid)
    {
        await using var monitor = new NpgsqlConnection(connectionString);
        await monitor.OpenAsync();

        var deadline = DateTime.UtcNow.AddSeconds(15);
        long waiting = 0;
        while (DateTime.UtcNow < deadline)
        {
            // Conta as esperas vindas da conexão que segura a trava OU de outra espera
            // "FOR NO KEY UPDATE" (a 2ª requisição fica atrás da 1ª na fila de tuplas).
            const string sql = @"SELECT count(*) FROM pg_stat_activity w
                WHERE w.wait_event_type = 'Lock' AND w.query LIKE '%FOR NO KEY UPDATE%'
                  AND (@holder = ANY(pg_blocking_pids(w.pid))
                       OR EXISTS (
                           SELECT 1 FROM unnest(pg_blocking_pids(w.pid)) AS b(pid)
                           JOIN pg_stat_activity h ON h.pid = b.pid
                           WHERE h.wait_event_type = 'Lock' AND h.query LIKE '%FOR NO KEY UPDATE%'))";
            await using var command = new NpgsqlCommand(sql, monitor);
            command.Parameters.AddWithValue("holder", holderPid);

            waiting = (long)(await command.ExecuteScalarAsync())!;
            if (waiting >= minimumWaiting)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Esperava pelo menos {minimumWaiting} aprovação(ões) bloqueada(s) na trava da ocorrência (FOR NO KEY UPDATE); havia {waiting}.");
    }

    internal static async Task<int> GetBackendPidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
