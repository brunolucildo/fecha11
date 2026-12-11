using System.Net;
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
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Concorrência da lista de espera (spec 0017) contra Postgres real. Modelo de
/// <see cref="ReviewReservationConcurrencyTests"/>: disparo simultâneo com
/// barreira (corridas livres, repetidas) e, nos casos determinísticos, trava
/// externa <c>FOR NO KEY UPDATE</c> na ocorrência com as requisições
/// enfileiradas atrás dela (confirmado em <c>pg_stat_activity</c>). Toda rodada
/// confere <c>ConfirmedCount</c> contra as linhas Confirmed e contra a capacidade.
/// </summary>
public sealed class WaitlistConcurrencyTests
{
    private const int Repetitions = 10;
    private const string FullType = OccurrenceFullType;

    // ---------------------------------------------------------------------
    // (a) entrar × entrar (mesmo usuário): nunca duas esperas, nunca 500.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_joins_by_same_user_yield_exactly_one_waitlisted_and_one_already_waitlisted_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-join-org");
        var userEmail = UniqueEmail("wlc-join-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken),
                    () => WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Waitlisted"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == WaitlistTestSupport.AlreadyWaitlistedProblemType));

                Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
                Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (a2) entrar × entrar (mesmo usuário), determinístico: as duas requisições
    // ficam enfileiradas atrás da trava externa da ocorrência (sem depender de
    // corrida de tempo). Uma vence (201 Waitlisted); a outra vê already-waitlisted.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_joins_by_same_user_queued_behind_external_lock_yield_one_waitlisted_and_one_already_waitlisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-jj-org");
        var userEmail = UniqueEmail("wlc-jj-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);

            var outcomes = await RunUnderExternalLockAsync(factory, fixture.OccurrenceId, async (waitForQueued) =>
            {
                var first = WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken);
                var second = WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken);
                await waitForQueued(2);
                return [first, second];
            });

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Waitlisted"));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == WaitlistTestSupport.AlreadyWaitlistedProblemType));

            Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (b) dois convites para a última vaga, enfileirados atrás da trava externa.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_invites_for_last_seat_queued_behind_external_lock_yield_one_confirmed_and_one_full()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-inv2-org");
        var emailA = UniqueEmail("wlc-inv2-a");
        var emailB = UniqueEmail("wlc-inv2-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, _) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await CreateVerifiedUserAsync(factory, client, emailB);

            // Capacidade 2 com o organizador: uma vaga livre.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationA = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Waitlisted);
            var reservationB = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Waitlisted);

            var outcomes = await RunUnderExternalLockAsync(factory, fixture.OccurrenceId, async (waitForQueued) =>
            {
                var first = WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationA, organizerToken);
                var second = WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationB, organizerToken);
                await waitForQueued(2);
                return [first, second];
            });

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Confirmed"));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == FullType));

            var loserId = outcomes[0].Status == HttpStatusCode.OK ? reservationB : reservationA;
            Assert.Equal(MatchReservationStatus.Waitlisted, (await ReadRowAsync(factory, loserId)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(state.TotalCapacity, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // (c) convite × aprovar (Pending) pela última vaga.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Invite_racing_approve_for_last_seat_yields_exactly_one_winner_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-invap-org");
        var waitlistEmail = UniqueEmail("wlc-invap-wl");
        var pendingEmail = UniqueEmail("wlc-invap-pd");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (waitlistId, _) = await CreateVerifiedUserAsync(factory, client, waitlistEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
                var waitlisted = await AddReviewReservationAsync(factory, fixture.OccurrenceId, waitlistId, MatchReservationStatus.Waitlisted);
                var pending = await AddReviewReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlisted, organizerToken),
                    () => PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, pending, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK && o.ReservationStatus == "Confirmed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == FullType));

                var inviteWon = outcomes[0].Status == HttpStatusCode.OK;
                Assert.Equal(inviteWon ? MatchReservationStatus.Confirmed : MatchReservationStatus.Waitlisted, (await ReadRowAsync(factory, waitlisted)).Status);
                Assert.Equal(inviteWon ? MatchReservationStatus.Pending : MatchReservationStatus.Confirmed, (await ReadRowAsync(factory, pending)).Status);

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, waitlistEmail);
            await CleanupAsync(factory, pendingEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (d) convite × solicitar (automático) pela última vaga.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Invite_racing_automatic_request_for_last_seat_never_exceeds_capacity_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-invrq-org");
        var waitlistEmail = UniqueEmail("wlc-invrq-wl");
        var requesterEmail = UniqueEmail("wlc-invrq-rq");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (waitlistId, _) = await CreateVerifiedUserAsync(factory, client, waitlistEmail);
            var (_, requesterToken) = await CreateVerifiedUserAsync(factory, client, requesterEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic);
                var waitlisted = await AddReviewReservationAsync(factory, fixture.OccurrenceId, waitlistId, MatchReservationStatus.Waitlisted);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlisted, organizerToken),
                    () => PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, requesterToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(1, outcomes.Count(o => o.Status is HttpStatusCode.OK or HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == FullType));

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
                Assert.True(state.ConfirmedCount <= state.TotalCapacity);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, waitlistEmail);
            await CleanupAsync(factory, requesterEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (e) convite × sair: as duas ordens, determinísticas (uma por teste).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Invite_first_then_leave_queued_behind_lock_leave_gets_409_and_seat_stays_consumed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-ilo-org");
        var userEmail = UniqueEmail("wlc-ilo-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadReviewOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            var reservationId = joined.ReservationId!.Value;
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);

            var outcomes = await RunUnderExternalLockAsync(factory, fixture.OccurrenceId, async (waitForQueued) =>
            {
                var invite = WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
                await waitForQueued(1);
                var leave = WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationId, userToken);
                await waitForQueued(2);
                return [invite, leave];
            });

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(HttpStatusCode.OK, outcomes[0].Status);
            Assert.Equal("Confirmed", outcomes[0].ReservationStatus);
            Assert.Equal(HttpStatusCode.Conflict, outcomes[1].Status);
            Assert.Equal(WaitlistTestSupport.NotWaitlistedProblemType, outcomes[1].ProblemType);

            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Leave_first_then_invite_queued_behind_lock_invite_gets_409_and_nothing_changes()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-lio-org");
        var userEmail = UniqueEmail("wlc-lio-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var fixture = await WaitlistTestSupport.FullAsync(factory, organizerId, MatchApprovalMode.Manual);
            var joined = await ReadReviewOutcomeAsync(await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken));
            var reservationId = joined.ReservationId!.Value;
            await CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, organizerId);

            var outcomes = await RunUnderExternalLockAsync(factory, fixture.OccurrenceId, async (waitForQueued) =>
            {
                var leave = WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationId, userToken);
                await waitForQueued(1);
                var invite = WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
                await waitForQueued(2);
                return [leave, invite];
            });

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(HttpStatusCode.OK, outcomes[0].Status);
            Assert.Equal("Cancelled", outcomes[0].ReservationStatus);
            Assert.Equal(HttpStatusCode.Conflict, outcomes[1].Status);
            Assert.Equal(WaitlistTestSupport.NotWaitlistedProblemType, outcomes[1].ProblemType);

            Assert.Equal(MatchReservationStatus.Cancelled, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId)));
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(0, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (f) cancelar ocorrência × entrar / convidar: sem deadlock e coerente.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cancel_occurrence_racing_join_completes_without_deadlock_and_stays_coherent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-cjoin-org");
        var userEmail = UniqueEmail("wlc-cjoin-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => CancelOccurrenceAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken),
                    () => WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(HttpStatusCode.OK, outcomes[0].Status);
                Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, fixture.OccurrenceId));

                var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId);
                if (outcomes[1].Status == HttpStatusCode.Created)
                {
                    // Entrou antes do cancelamento: a fila fica intacta (não há limpeza na fila ao cancelar a ocorrência).
                    Assert.Equal(MatchReservationStatus.Waitlisted, Assert.Single(statuses));
                }
                else
                {
                    Assert.Equal(HttpStatusCode.Conflict, outcomes[1].Status);
                    Assert.Equal(OccurrenceClosedType, outcomes[1].ProblemType);
                    Assert.Empty(statuses);
                }

                Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    [Fact]
    public async Task Cancel_occurrence_racing_invite_completes_without_deadlock_and_stays_coherent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-cinv-org");
        var userEmail = UniqueEmail("wlc-cinv-user");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, userEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                // Capacidade 2: organizador + uma vaga livre para o convite.
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
                var waitlisted = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userId, MatchReservationStatus.Waitlisted);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => CancelOccurrenceAsync(client, fixture.MatchId, fixture.OccurrenceId, organizerToken),
                    () => WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlisted, organizerToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                Assert.Equal(HttpStatusCode.OK, outcomes[0].Status);
                Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, fixture.OccurrenceId));

                var row = (await ReadRowAsync(factory, waitlisted)).Status;
                if (outcomes[1].Status == HttpStatusCode.OK)
                {
                    Assert.Equal(MatchReservationStatus.Confirmed, row);
                }
                else
                {
                    Assert.Equal(HttpStatusCode.Conflict, outcomes[1].Status);
                    Assert.Equal(OccurrenceClosedType, outcomes[1].ProblemType);
                    Assert.Equal(MatchReservationStatus.Waitlisted, row);
                }

                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(row == MatchReservationStatus.Confirmed ? 2 : 1, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (g) entrar × solicitar do mesmo usuário: no máximo uma reserva na fila/ativa.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Join_racing_request_by_same_user_leaves_at_most_one_active_or_waiting_row_in_every_repetition()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("wlc-jr-org");
        var userEmail = UniqueEmail("wlc-jr-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userId, userToken) = await CreateVerifiedUserAsync(factory, client, userEmail);

            for (var repetition = 0; repetition < Repetitions; repetition++)
            {
                var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);

                var outcomes = await FireSimultaneouslyAsync(
                [
                    () => WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken),
                    () => PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, userToken),
                ]);

                Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
                // Um dos dois sempre vence; o outro recebe 409 (already-waitlisted ou already-reserved).
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Created));
                Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict));

                var statuses = await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userId);
                Assert.Single(statuses);
                Assert.Contains(statuses[0], new[] { MatchReservationStatus.Waitlisted, MatchReservationStatus.Pending });
                Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Dispara as requisições juntas (barreira) e devolve os resultados na ordem recebida.</summary>
    private static async Task<IReadOnlyList<ReviewOutcome>> FireSimultaneouslyAsync(
        IReadOnlyList<Func<Task<HttpResponseMessage>>> requests)
    {
        var ready = 0;
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = requests.Select(send => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == requests.Count)
            {
                allReady.TrySetResult();
            }

            await release.Task;
            using var response = await send();
            return await ReadAnyOutcomeAsync(response);
        })).ToArray();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        return await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));
    }

    /// <summary>
    /// Lê a resposta de qualquer rota (convite, sair, solicitar, cancelar ocorrência):
    /// problema (4xx/5xx) vira <c>ProblemType</c>; sucesso vira <c>ReservationStatus</c>
    /// quando o corpo traz <c>status</c> em texto (a rota de cancelar ocorrência não traz).
    /// </summary>
    private static async Task<ReviewOutcome> ReadAnyOutcomeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ReviewOutcome(response.StatusCode, null, null, null, body);
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if ((int)response.StatusCode >= 400)
        {
            var problem = root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String ? type.GetString() : null;
            return new ReviewOutcome(response.StatusCode, problem, null, null, body);
        }

        var status = root.TryGetProperty("status", out var statusValue) && statusValue.ValueKind == JsonValueKind.String
            ? statusValue.GetString()
            : null;
        var reservationId = root.TryGetProperty("reservationId", out var idValue) && idValue.ValueKind == JsonValueKind.String
            ? idValue.GetGuid()
            : (Guid?)null;
        return new ReviewOutcome(response.StatusCode, null, status, reservationId, body);
    }

    /// <summary>Espera as respostas já disparadas (na ordem dada), com timeout de 60 s cada.</summary>
    private static async Task<IReadOnlyList<ReviewOutcome>> CollectAsync(IReadOnlyList<Task<HttpResponseMessage>> pending)
    {
        var outcomes = new List<ReviewOutcome>();
        foreach (var task in pending)
        {
            using var response = await task.WaitAsync(TimeSpan.FromSeconds(60));
            outcomes.Add(await ReadAnyOutcomeAsync(response));
        }

        return outcomes;
    }

    /// <summary>
    /// Segura a trava da ocorrência numa transação externa. O callback dispara as
    /// requisições e chama <c>waitForQueued(n)</c> para esperar que <c>n</c> estejam
    /// bloqueadas atrás dela; devolve as tarefas em andamento. Só então a trava é
    /// liberada (commit sem alterar nada) e as respostas são coletadas: coletar
    /// antes do commit travaria até o timeout do Npgsql.
    /// </summary>
    private static async Task<IReadOnlyList<ReviewOutcome>> RunUnderExternalLockAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Func<Func<int, Task>, Task<IReadOnlyList<Task<HttpResponseMessage>>>> start)
    {
        var connectionString = ReviewReservationConcurrencyTests.GetConnectionString(factory);
        await using var holder = new NpgsqlConnection(connectionString);
        await holder.OpenAsync();
        await using var transaction = await holder.BeginTransactionAsync();
        await ReviewReservationConcurrencyTests.LockOccurrenceRowAsync(holder, transaction, occurrenceId);
        var holderPid = await ReviewReservationConcurrencyTests.GetBackendPidAsync(holder, transaction);

        Func<int, Task> waitForQueued = minimumWaiting =>
            ReviewReservationConcurrencyTests.WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting, holderPid);

        var pending = await start(waitForQueued);
        await transaction.CommitAsync();
        return await CollectAsync(pending);
    }

    private static Task<HttpResponseMessage> CancelOccurrenceAsync(HttpClient client, Guid matchId, Guid occurrenceId, string token) =>
        WaitlistTestSupport.PostAsync(client, $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/cancel", token);

    private static async Task<MatchOccurrenceStatus> ReadOccurrenceStatusAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.Id == occurrenceId)
            .Select(o => o.Status)
            .SingleAsync();
    }
}
