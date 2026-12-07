using System.Net;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.CancelRemoveTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationConcurrencyTests;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Concorrência de cancelar/remover (spec 0011, R6, R7, R9) contra Postgres real.
/// Cada rodada cria a ocorrência e as reservas direto no banco, dispara as
/// requisições com barreira e confere <c>MatchReservations</c> e <c>ConfirmedCount</c>.
/// </summary>
public sealed class CancelRemoveConcurrencyTests
{
    private const int Repetitions = 20;

    [Fact]
    public async Task Two_simultaneous_cancels_of_same_confirmed_both_200_and_decrement_once()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-cc-org");
        var playerEmail = UniqueEmail("crc-cc-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                // Capacidade 3: organizador + jogador confirmados (ConfirmedCount = 2).
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

                var outcomes = await FireAsync(
                [
                    () => PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken),
                    () => PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.All(outcomes, o => Assert.Equal(HttpStatusCode.OK, o.Status));
                Assert.All(outcomes, o => Assert.Equal("Cancelled", o.ReservationStatus));

                Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, reservationId)).Status);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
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
    public async Task Two_simultaneous_removes_of_same_confirmed_yield_one_200_one_409_and_decrement_once()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-rr-org");
        var playerEmail = UniqueEmail("crc-rr-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

                var outcomes = await FireAsync(
                [
                    () => PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                    () => PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Removed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == ReservationNotConfirmedType));

                Assert.Equal(MatchReservationStatus.Removed, (await ReadRowAsync(factory, reservationId)).Status);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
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
    public async Task Cancel_racing_approve_on_same_pending_always_ends_cancelled_with_invariant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-ca-org");
        var playerEmail = UniqueEmail("crc-ca-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

                var outcomes = await FireAsync(
                [
                    () => PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken),
                    () => PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                ]);

                // Cancelar vence sempre (Pending ou Confirmed). Aprovar vence só se rodar antes.
                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Cancelled"));
                // Aprovar: 200 se rodou antes do cancelamento, senão 409 reservation-not-pending.
                Assert.All(outcomes, o => Assert.True(
                    o.Status == HttpStatusCode.OK || o.ProblemType == ReservationNotPendingType,
                    $"Resultado inesperado: {(int)o.Status} {o.ProblemType} {o.RawBody}"));

                Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, reservationId)).Status);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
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
    public async Task Cancel_racing_remove_on_same_confirmed_exactly_one_wins_and_decrements_once()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-cr-org");
        var playerEmail = UniqueEmail("crc-cr-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

                var outcomes = await FireAsync(
                [
                    () => PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken),
                    () => PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                var winners = outcomes.Where(o => o.Status == HttpStatusCode.OK).ToArray();
                var losers = outcomes.Where(o => o.Status == HttpStatusCode.Conflict).ToArray();
                Assert.Single(winners);
                Assert.Single(losers);

                // Quem perdeu: cancelar após remover = reservation-not-active; remover após cancelar = reservation-not-confirmed.
                var expectedLoserType = winners[0].ReservationStatus == "Cancelled"
                    ? ReservationNotConfirmedType
                    : CancelRemoveTestSupport.ReservationNotActiveType;
                Assert.Equal(expectedLoserType, losers[0].ProblemType);

                var finalStatus = (await ReadRowAsync(factory, reservationId)).Status;
                Assert.Equal(winners[0].ReservationStatus, finalStatus.ToString());

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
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
    public async Task Cancel_racing_new_request_by_same_user_keeps_invariant_and_one_active_at_most()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-cn-org");
        var playerEmail = UniqueEmail("crc-cn-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
                var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

                var outcomes = await FireAsync(
                [
                    () => PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken),
                    () => PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                var cancel = outcomes[0];
                var request = outcomes[1];
                Assert.Equal(HttpStatusCode.OK, cancel.Status);
                Assert.Equal("Cancelled", cancel.ReservationStatus);

                // Pedido antes do cancelamento: 409 already-reserved. Depois: 201 Pending (manual).
                if (request.Status == HttpStatusCode.Created)
                {
                    Assert.Equal("Pending", request.ReservationStatus);
                    var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId);
                    Assert.Equal(2, statuses.Count);
                    Assert.Equal(1, statuses.Count(s => s == MatchReservationStatus.Pending));
                    Assert.Equal(1, statuses.Count(s => s == MatchReservationStatus.Cancelled));
                }
                else
                {
                    Assert.Equal(HttpStatusCode.Conflict, request.Status);
                    Assert.Equal(AlreadyReservedType, request.ProblemType);
                    var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId);
                    Assert.Equal(new[] { MatchReservationStatus.Cancelled }, statuses);
                }

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(1, state.ConfirmedCount);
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
    // (FOR NO KEY UPDATE). As requisições ficam bloqueadas (confirmado em
    // pg_stat_activity); ao soltar, a segunda vê o estado já decidido.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Two_cancels_queued_behind_external_lock_are_serialized_into_one_decrement()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-q-cc-org");
        var playerEmail = UniqueEmail("crc-q-cc-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingA = PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken);
            var pendingB = PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var responseA = await pendingA.WaitAsync(TimeSpan.FromSeconds(60));
            using var responseB = await pendingB.WaitAsync(TimeSpan.FromSeconds(60));
            var outcomes = new[] { await ReadReviewOutcomeAsync(responseA), await ReadReviewOutcomeAsync(responseB) };

            Assert.All(outcomes, o => Assert.Equal(HttpStatusCode.OK, o.Status));
            Assert.All(outcomes, o => Assert.Equal("Cancelled", o.ReservationStatus));
            Assert.Equal(MatchReservationStatus.Cancelled, (await ReadRowAsync(factory, reservationId)).Status);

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
    public async Task Cancel_and_remove_queued_behind_external_lock_yield_one_winner_and_one_decrement()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("crc-q-cr-org");
        var playerEmail = UniqueEmail("crc-q-cr-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingCancel = PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken);
            var pendingRemove = PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var responseCancel = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            using var responseRemove = await pendingRemove.WaitAsync(TimeSpan.FromSeconds(60));
            var outcomes = new[] { await ReadReviewOutcomeAsync(responseCancel), await ReadReviewOutcomeAsync(responseRemove) };

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict));

            var finalStatus = (await ReadRowAsync(factory, reservationId)).Status;
            Assert.Contains(finalStatus, new[] { MatchReservationStatus.Cancelled, MatchReservationStatus.Removed });

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    private static async Task<IReadOnlyList<ReviewOutcome>> FireAsync(
        IReadOnlyList<Func<Task<HttpResponseMessage>>> sends)
    {
        var ready = 0;
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = sends.Select(send => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == sends.Count)
            {
                allReady.TrySetResult();
            }

            await release.Task;
            using var response = await send();
            return await ReadReviewOutcomeAsync(response);
        })).ToArray();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));
    }
}
