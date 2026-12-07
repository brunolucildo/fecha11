using System.Net;
using System.Net.Http.Headers;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Concorrência real da solicitação de reserva (spec 0010, R8, D2) contra
/// Postgres real. Usuários criados uma vez por teste (rate limit de 100/min por
/// IP), ocorrências inseridas direto no banco, disparo simultâneo com barreira.
/// Cada rodada confere linhas em <c>MatchReservations</c> e <c>ConfirmedCount</c>.
/// </summary>
public sealed class RequestReservationConcurrencyTests
{
    private const int LastSeatRepetitions = 50;
    private const int CrowdRepetitions = 10;
    private const int SameUserRepetitions = 20;

    // ---------------------------------------------------------------------
    // (a) 2 usuários disputando a última vaga, 50 repetições.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_users_racing_for_last_seat_yield_exactly_one_confirmed_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("race-last-org");
        var emailA = UniqueEmail("race-last-a");
        var emailB = UniqueEmail("race-last-b");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, tokenA) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, tokenB) = await CreateVerifiedUserAsync(factory, client, emailB);

            for (var repetition = 0; repetition < LastSeatRepetitions; repetition++)
            {
                // Capacidade 2 com o organizador já dentro: exatamente 1 vaga livre.
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic);

                var outcomes = await FireSimultaneouslyAsync(client, fixture, [tokenA, tokenB]);

                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));
                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Equal(2, state.Statuses.Count(s => s == MatchReservationStatus.Confirmed));

                var winners = (await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userA)).Count
                    + (await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userB)).Count;
                Assert.Equal(1, winners);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // (b) 20 usuários para 5 vagas.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Twenty_users_for_five_seats_yield_five_confirmed_fifteen_full_and_no_server_error()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("race-crowd-org");
        var playerEmails = Enumerable.Range(0, 20).Select(i => UniqueEmail($"race-crowd-{i:D2}")).ToArray();

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var tokens = new List<(Guid UserId, string Token)>();
            foreach (var email in playerEmails)
            {
                tokens.Add(await CreateVerifiedUserAsync(factory, client, email));
            }

            for (var repetition = 0; repetition < CrowdRepetitions; repetition++)
            {
                // Capacidade 6 com o organizador dentro: 5 vagas livres.
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 6, approvalMode: MatchApprovalMode.Automatic);

                var outcomes = await FireSimultaneouslyAsync(client, fixture, tokens.Select(t => t.Token).ToArray());

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(5, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
                Assert.Equal(15, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(6, state.ConfirmedCount);
                Assert.Equal(6, state.Statuses.Count(s => s == MatchReservationStatus.Confirmed));
                Assert.Equal(6, state.Statuses.Count); // sem linha extra de perdedor
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            foreach (var email in playerEmails)
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // (c) Mesmo usuário 5x simultâneas: capacidade folgada e última vaga.
    // Nunca occurrence-full: a repetição do mesmo usuário é already-reserved.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Same_user_five_times_with_free_capacity_yields_one_row_and_already_reserved_for_the_rest()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("same-free-org");
        var playerEmail = UniqueEmail("same-free-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < SameUserRepetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 10, approvalMode: MatchApprovalMode.Automatic);

                var outcomes = await FireSimultaneouslyAsync(client, fixture, Enumerable.Repeat(playerToken, 5).ToArray());

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
                Assert.Equal(4, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == AlreadyReservedType));
                Assert.DoesNotContain(outcomes, o => o.ProblemType == OccurrenceFullType);

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Same_user_five_times_on_last_seat_yields_one_row_and_already_reserved_never_full()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("same-last-org");
        var playerEmail = UniqueEmail("same-last-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            for (var repetition = 0; repetition < SameUserRepetitions; repetition++)
            {
                // Capacidade 2 com o organizador dentro: a última vaga é exatamente a do jogador.
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic);

                var outcomes = await FireSimultaneouslyAsync(client, fixture, Enumerable.Repeat(playerToken, 5).ToArray());

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
                Assert.Equal(4, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == AlreadyReservedType));
                Assert.DoesNotContain(outcomes, o => o.ProblemType == OccurrenceFullType);

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Equal(2, state.Statuses.Count(s => s == MatchReservationStatus.Confirmed));
                Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (d) Serialização determinística: a trava da ocorrência é segurada por
    // uma conexão externa; 2 requisições de usuários diferentes ficam
    // bloqueadas em "FOR NO KEY UPDATE" (pg_stat_activity). Ao soltar a trava
    // sem alterar nada, exatamente 1 vence e 1 recebe occurrence-full.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_requests_queued_behind_external_lock_are_serialized_into_one_confirmed_and_one_full()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("queued-org");
        var emailA = UniqueEmail("queued-a");
        var emailB = UniqueEmail("queued-b");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, tokenA) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, tokenB) = await CreateVerifiedUserAsync(factory, client, emailB);
            // Capacidade 2 com o organizador dentro: exatamente 1 vaga livre (última vaga).
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingA = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, tokenA);
            var pendingB = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, tokenB);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            // Solta a trava sem alterar nada: só commit.
            await transaction.CommitAsync();

            using var responseA = await pendingA.WaitAsync(TimeSpan.FromSeconds(60));
            using var responseB = await pendingB.WaitAsync(TimeSpan.FromSeconds(60));
            var outcomes = new[] { await ReadOutcomeAsync(responseA), await ReadOutcomeAsync(responseB) };

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(2, state.Statuses.Count(s => s == MatchReservationStatus.Confirmed));
            Assert.True(state.ConfirmedCount <= state.TotalCapacity);

            var winners = (await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userA)).Count
                + (await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userB)).Count;
            Assert.Equal(1, winners);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // (4) Revalidação sob a trava. A requisição é segurada na trava da
    // ocorrência por uma transação externa; enquanto isso a ocorrência (ou a
    // partida) muda. Ao soltar a trava, a requisição tem de ler o estado novo,
    // sem consumir vaga. Determinístico: espera-se (pg_stat_activity) até a
    // requisição estar bloqueada em "FOR NO KEY UPDATE" antes de alterar.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Occurrence_cancelled_while_request_waits_on_lock_is_seen_after_lock_and_no_seat_is_taken()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("lock-cancel-org");
        var playerEmail = UniqueEmail("lock-cancel-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);

            var pending = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString);

            // Cancela a ocorrência dentro da mesma trava e confirma (libera a requisição).
            await using (var cancel = new NpgsqlCommand(
                "UPDATE \"MatchOccurrences\" SET \"Status\" = @cancelled WHERE \"Id\" = @id", holder, transaction))
            {
                cancel.Parameters.AddWithValue("cancelled", (int)MatchOccurrenceStatus.Cancelled);
                cancel.Parameters.AddWithValue("id", fixture.OccurrenceId);
                Assert.Equal(1, await cancel.ExecuteNonQueryAsync());
            }

            await transaction.CommitAsync();

            using var response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
            var outcome = await ReadOutcomeAsync(response);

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
    public async Task Approval_mode_changed_to_manual_while_request_waits_on_lock_yields_pending_without_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("lock-mode-org");
        var playerEmail = UniqueEmail("lock-mode-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            // Pré-checagem (sem trava) lê Automatic; sob a trava, Manual.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);

            var pending = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString);

            await using (var mode = new NpgsqlCommand(
                "UPDATE \"Matches\" SET \"ApprovalMode\" = @manual WHERE \"Id\" = @id", holder, transaction))
            {
                mode.Parameters.AddWithValue("manual", (int)MatchApprovalMode.Manual);
                mode.Parameters.AddWithValue("id", fixture.MatchId);
                Assert.Equal(1, await mode.ExecuteNonQueryAsync());
            }

            await transaction.CommitAsync();

            using var response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
            var outcome = await ReadOutcomeAsync(response);

            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Pending", outcome.ReservationStatus);

            // Sob modo manual a vaga não é consumida.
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

    // ---------------------------------------------------------------------
    // (e) Cancelamento da partida x pedido de reserva, ambos presos na trava
    // da ocorrência. Desfechos válidos (a ordem de quem pega a trava depois
    // da soltura não é determinística): (1) a reserva confirma antes do
    // cancelamento; (2) o cancelamento vence e a reserva recebe
    // occurrence-closed. Em qualquer caso o invariante se mantém.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cancel_racing_with_reservation_on_locked_occurrence_yields_a_valid_outcome_and_keeps_invariant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cancel-race-org");
        var playerEmail = UniqueEmail("cancel-race-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingCancel = SendCancelAsync(client, fixture.MatchId, organizerToken);
            var pendingReserve = PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            using var reserveResponse = await pendingReserve.WaitAsync(TimeSpan.FromSeconds(60));
            var reserve = await ReadOutcomeAsync(reserveResponse);

            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.True((int)reserve.Status < 500, $"Pedido de reserva devolveu {(int)reserve.Status}.");

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            var (matchStatus, occurrenceStatus) = await ReadCancellationStatusAsync(factory, fixture.MatchId, fixture.OccurrenceId);
            Assert.Equal(MatchStatus.Cancelled, matchStatus);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, occurrenceStatus);

            var playerStatuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId);
            if (reserve.Status == HttpStatusCode.Created && reserve.ReservationStatus == "Confirmed")
            {
                // Desfecho 1: a reserva confirmou antes do cancelamento.
                Assert.Equal(2, state.ConfirmedCount);
                Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(playerStatuses));
            }
            else
            {
                // Desfecho 2: o cancelamento venceu.
                Assert.Equal(HttpStatusCode.Conflict, reserve.Status);
                Assert.Equal(OccurrenceClosedType, reserve.ProblemType);
                Assert.Equal(1, state.ConfirmedCount);
                Assert.Empty(playerStatuses);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (f) Cancelar partida com reservas mantém reservas e ConfirmedCount, e
    // cancelar de novo é idempotente (200 nas duas vezes, nada muda).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cancel_keeps_confirmed_reservations_and_confirmed_count_and_second_cancel_is_idempotent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cancel-keep-org");
        var playerEmail = UniqueEmail("cancel-keep-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            using var reserveResponse = await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken);
            var reserve = await ReadOutcomeAsync(reserveResponse);
            Assert.Equal(HttpStatusCode.Created, reserve.Status);
            Assert.Equal("Confirmed", reserve.ReservationStatus);
            var reservationId = reserve.ReservationId;

            var before = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, before.ConfirmedCount);

            using var first = await SendCancelAsync(client, fixture.MatchId, organizerToken);
            using var second = await SendCancelAsync(client, fixture.MatchId, organizerToken);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            var after = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, after.ConfirmedCount);
            Assert.Equal(2, after.Statuses.Count(s => s == MatchReservationStatus.Confirmed));

            var (matchStatus, occurrenceStatus) = await ReadCancellationStatusAsync(factory, fixture.MatchId, fixture.OccurrenceId);
            Assert.Equal(MatchStatus.Cancelled, matchStatus);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, occurrenceStatus);

            // A reserva continua a mesma linha, ainda Confirmed.
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var kept = await db.Set<MatchReservation>().AsNoTracking()
                .SingleAsync(r => r.OccurrenceId == fixture.OccurrenceId && r.UserId == playerId);
            Assert.Equal(reservationId, kept.Id);
            Assert.Equal(MatchReservationStatus.Confirmed, kept.Status);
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

    private static Task<HttpResponseMessage> SendCancelAsync(HttpClient client, Guid matchId, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<(MatchStatus Match, MatchOccurrenceStatus Occurrence)> ReadCancellationStatusAsync(
        WebApplicationFactory<Program> factory,
        Guid matchId,
        Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == occurrenceId);
        return (match.Status, occurrence.Status);
    }

    /// <summary>
    /// Dispara uma requisição por token, todas ao mesmo tempo: cada tarefa
    /// sinaliza que chegou e espera a liberação; só depois de todas chegarem a
    /// liberação é dada (barreira sem bloquear threads do pool).
    /// </summary>
    private static async Task<IReadOnlyList<Outcome>> FireSimultaneouslyAsync(
        HttpClient client,
        Fixture fixture,
        IReadOnlyList<string> tokens)
    {
        var ready = 0;
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = tokens.Select(token => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == tokens.Count)
            {
                allReady.TrySetResult();
            }

            await release.Task;
            using var response = await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, token);
            return await ReadOutcomeAsync(response);
        })).ToArray();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));
    }

    private static string GetConnectionString(WebApplicationFactory<Program> factory)
    {
        // Lê a configuração (com senha); o GetConnectionString() do DbContext pode vir sem ela.
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        return configuration.GetConnectionString("Fecha11Db")
            ?? throw new InvalidOperationException("ConnectionStrings:Fecha11Db não configurada para o teste.");
    }

    private static async Task LockOccurrenceRowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid occurrenceId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT \"Id\" FROM \"MatchOccurrences\" WHERE \"Id\" = @id FOR NO KEY UPDATE",
            connection,
            transaction);
        command.Parameters.AddWithValue("id", occurrenceId);
        Assert.NotNull(await command.ExecuteScalarAsync());
    }

    /// <summary>
    /// Espera (até 15 s) até que pelo menos <paramref name="minimumWaiting"/>
    /// sessões estejam bloqueadas por trava na consulta "FOR NO KEY UPDATE".
    /// Quando <paramref name="holderPid"/> é informado, só conta sessões cujo
    /// bloqueio vem da conexão que segura a trava (<c>pg_blocking_pids</c>), para
    /// não contar esperas de outros testes que rodam em paralelo no mesmo banco.
    /// </summary>
    private static async Task WaitUntilBlockedOnOccurrenceLockAsync(
        string connectionString,
        int minimumWaiting = 1,
        int? holderPid = null)
    {
        await using var monitor = new NpgsqlConnection(connectionString);
        await monitor.OpenAsync();

        var deadline = DateTime.UtcNow.AddSeconds(15);
        long waiting = 0;
        while (DateTime.UtcNow < deadline)
        {
            var sql = holderPid is null
                ? "SELECT count(*) FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query LIKE '%FOR NO KEY UPDATE%'"
                // Conta as esperas que vêm da conexão que segura a trava OU de outra
                // espera "FOR NO KEY UPDATE" (a 2ª requisição fica na fila de tuplas
                // atrás da 1ª, e não diretamente atrás da conexão segurando a trava).
                : @"SELECT count(*) FROM pg_stat_activity w
                    WHERE w.wait_event_type = 'Lock' AND w.query LIKE '%FOR NO KEY UPDATE%'
                      AND (@holder = ANY(pg_blocking_pids(w.pid))
                           OR EXISTS (
                               SELECT 1 FROM unnest(pg_blocking_pids(w.pid)) AS b(pid)
                               JOIN pg_stat_activity h ON h.pid = b.pid
                               WHERE h.wait_event_type = 'Lock' AND h.query LIKE '%FOR NO KEY UPDATE%'))";
            await using var command = new NpgsqlCommand(sql, monitor);
            if (holderPid is not null)
            {
                command.Parameters.AddWithValue("holder", holderPid.Value);
            }

            waiting = (long)(await command.ExecuteScalarAsync())!;
            if (waiting >= minimumWaiting)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Esperava pelo menos {minimumWaiting} requisição(ões) bloqueada(s) na trava da ocorrência (FOR NO KEY UPDATE); havia {waiting}.");
    }

    private static async Task<int> GetBackendPidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
