using System.Net;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Trava de capacidade com vagas já preenchidas por jogadores de fora do app
/// (spec 0033, fatia 1, ADR 0036) contra Postgres real: reservar, aprovar,
/// convidar da lista de espera e entrar na fila respeitam
/// <c>ConfirmedCount + ExternalConfirmedCount &lt;= TotalCapacity</c>.
/// </summary>
public sealed class ExternalSlotsSeatGateTests
{
    private const int Players = 10;

    [Fact]
    public async Task Ten_simultaneous_requests_on_15_with_8_filled_confirm_exactly_seven_and_never_exceed_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ext-race-org");
        var playerEmails = Enumerable.Range(0, Players).Select(i => UniqueEmail($"ext-race-{i:D2}")).ToArray();

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var tokens = new List<string>();
            foreach (var email in playerEmails)
            {
                tokens.Add((await CreateVerifiedUserAsync(factory, client, email)).Item2);
            }

            // 15 vagas: 1 do organizador (ConfirmedCount) + 7 de fora = 8 preenchidas.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 15, approvalMode: MatchApprovalMode.Automatic);
            await SetExternalAsync(factory, fixture.OccurrenceId, 7);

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
            var outcomes = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));

            Assert.DoesNotContain(outcomes, o => (int)o.Status >= 500);
            Assert.Equal(7, outcomes.Count(o => o.Status == HttpStatusCode.Created && o.ReservationStatus == "Confirmed"));
            Assert.Equal(3, outcomes.Count(o => o.Status == HttpStatusCode.Conflict && o.ProblemType == OccurrenceFullType));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(8, state.ConfirmedCount);
            Assert.Equal(15, state.ConfirmedCount + await ReadExternalAsync(factory, fixture.OccurrenceId));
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

    [Fact]
    public async Task Approve_pending_respects_the_sum_and_returns_full_when_external_slots_fill_the_rest()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ext-appr-org");
        var emailA = UniqueEmail("ext-appr-a");
        var emailB = UniqueEmail("ext-appr-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, _) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await CreateVerifiedUserAsync(factory, client, emailB);

            // Capacidade 4: organizador 1 + externos 2 = 3, sobra 1 vaga.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 4, approvalMode: MatchApprovalMode.Manual);
            await SetExternalAsync(factory, fixture.OccurrenceId, 2);
            var pendingA = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Pending);
            var pendingB = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Pending);

            using var first = await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, pendingA, organizerToken);
            var firstOutcome = await ReadReviewOutcomeAsync(first);
            Assert.Equal(HttpStatusCode.OK, firstOutcome.Status);
            Assert.Equal("Confirmed", firstOutcome.ReservationStatus);

            using var second = await PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, pendingB, organizerToken);
            var secondOutcome = await ReadReviewOutcomeAsync(second);
            Assert.Equal(HttpStatusCode.Conflict, secondOutcome.Status);
            Assert.Equal(OccurrenceFullType, secondOutcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, pendingB)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
            Assert.Equal(4, state.ConfirmedCount + await ReadExternalAsync(factory, fixture.OccurrenceId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Invite_from_waitlist_respects_the_sum_and_returns_full_when_external_slots_fill_the_rest()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ext-inv-org");
        var emailA = UniqueEmail("ext-inv-a");
        var emailB = UniqueEmail("ext-inv-b");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, _) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await CreateVerifiedUserAsync(factory, client, emailB);

            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 4, approvalMode: MatchApprovalMode.Manual);
            await SetExternalAsync(factory, fixture.OccurrenceId, 2);
            var waitA = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Waitlisted);
            var waitB = await AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Waitlisted);

            using var first = await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitA, organizerToken);
            var firstOutcome = await ReadReviewOutcomeAsync(first);
            Assert.Equal(HttpStatusCode.OK, firstOutcome.Status);
            Assert.Equal("Confirmed", firstOutcome.ReservationStatus);

            using var second = await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitB, organizerToken);
            var secondOutcome = await ReadReviewOutcomeAsync(second);
            Assert.Equal(HttpStatusCode.Conflict, secondOutcome.Status);
            Assert.Equal(OccurrenceFullType, secondOutcome.ProblemType);
            Assert.Equal(MatchReservationStatus.Waitlisted, (await ReadRowAsync(factory, waitB)).Status);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Waitlist_accepts_only_when_the_sum_fills_the_occurrence()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("ext-wl-org");
        var emailA = UniqueEmail("ext-wl-a");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (userA, tokenA) = await CreateVerifiedUserAsync(factory, client, emailA);

            // Capacidade 3: organizador 1 + externos 1 = 2 → ainda há 1 vaga, fila recusada.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Automatic);
            await SetExternalAsync(factory, fixture.OccurrenceId, 1);

            using var early = await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, tokenA);
            var earlyOutcome = await ReadOutcomeAsync(early);
            Assert.Equal(HttpStatusCode.Conflict, earlyOutcome.Status);
            Assert.Equal(WaitlistTestSupport.SeatsAvailableProblemType, earlyOutcome.ProblemType);
            Assert.Empty(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, userA));

            // Externos 2 → soma 3 = capacidade: lotada pela soma, a fila aceita.
            await SetExternalAsync(factory, fixture.OccurrenceId, 2);
            using var late = await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, tokenA);
            var lateOutcome = await ReadOutcomeAsync(late);
            Assert.Equal(HttpStatusCode.Created, lateOutcome.Status);
            Assert.Equal("Waitlisted", lateOutcome.ReservationStatus);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, emailA);
        }
    }

    private static async Task SetExternalAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, int external)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE \"MatchOccurrences\" SET \"ExternalConfirmedCount\" = {external} WHERE \"Id\" = {occurrenceId}");
    }

    private static async Task<int> ReadExternalAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.Id == occurrenceId)
            .Select(o => o.ExternalConfirmedCount)
            .SingleAsync();
    }
}
