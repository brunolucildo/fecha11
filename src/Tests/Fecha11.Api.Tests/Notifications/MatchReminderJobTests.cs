using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Lembrete de partida (spec 0018, R7): <see cref="SendMatchRemindersJob"/>
/// resolvido pelo container, com relógio fixo. Cobre a janela de 3 h, os
/// destinatários (confirmados, organizador incluído), o que fica de fora,
/// idempotência sequencial e em paralelo, e a antecedência configurável.
/// O registro recorrente <c>match-reminders</c> só existe com
/// <c>Hangfire:StartServer</c> ligado; isso não é testado aqui (ver relatório).
/// </summary>
public sealed class MatchReminderJobTests
{
    private const string Prefix = "not-job";

    // ---------------------------------------------------------------------
    // Janela e destinatários.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Occurrence_inside_window_reminds_every_confirmed_user_including_organizer_once()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-win-org");
        var emailP1 = UniqueEmail($"{Prefix}-win-p1");
        var emailP2 = UniqueEmail($"{Prefix}-win-p2");
        var emailPend = UniqueEmail($"{Prefix}-win-pend");
        var emailWait = UniqueEmail($"{Prefix}-win-wait");
        var emailCanc = UniqueEmail($"{Prefix}-win-canc");
        var allEmails = new[] { emailOrg, emailP1, emailP2, emailPend, emailWait, emailCanc };

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (p1, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailP1);
            var (p2, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailP2);
            var (pend, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPend);
            var (wait, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailWait);
            var (canc, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailCanc);

            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2).AddMinutes(59));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, p1, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, p2, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, pend, MatchReservationStatus.Pending);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, wait, MatchReservationStatus.Waitlisted);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, canc, MatchReservationStatus.Cancelled);

            await RunJobAsync(factory);

            foreach (var user in new[] { orgId, p1, p2 })
            {
                var row = Assert.Single(await ReadForUserAsync(factory, user, NotificationTypes.MatchReminder));
                Assert.Equal(fixture.OccurrenceId.ToString(), row.DedupeKey);
                Assert.Equal(fixture.OccurrenceId.ToString(), row.Payload["occurrenceId"]);
                Assert.Equal(fixture.MatchId.ToString(), row.Payload["matchId"]);
                Assert.False(row.Payload.ContainsKey("actorUserId"));
                Assert.Null(row.ReadAt);
            }

            foreach (var user in new[] { pend, wait, canc })
            {
                Assert.Equal(0, await CountAsync(factory, user));
            }
        }
        finally
        {
            await CleanupAllAsync(factory, allEmails);
        }
    }

    [Fact]
    public async Task Occurrences_outside_window_past_or_cancelled_get_no_reminder()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-out-org");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(3).AddMinutes(1));
            await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(10));
            await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(-1));
            await ReservationTestSupport.InsertOccurrenceAsync(
                factory, orgId, totalCapacity: 10, startsAt: now.AddHours(1), occurrenceStatus: MatchOccurrenceStatus.Cancelled);
            await ReservationTestSupport.InsertOccurrenceAsync(
                factory, orgId, totalCapacity: 10, startsAt: now.AddHours(1), matchStatus: MatchStatus.Cancelled);

            await RunJobAsync(factory);

            Assert.Equal(0, await CountAsync(factory, orgId, NotificationTypes.MatchReminder));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    [Fact]
    public async Task Occurrence_starting_at_exactly_now_is_not_reminded_but_one_second_before_three_hours_is()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-edge-org");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var atNow = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now);
            var edge = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(3).AddSeconds(-1));

            await RunJobAsync(factory);

            var rows = await ReadForUserAsync(factory, orgId, NotificationTypes.MatchReminder);
            var row = Assert.Single(rows);
            Assert.Equal(edge.OccurrenceId.ToString(), row.DedupeKey);
            Assert.NotEqual(atNow.OccurrenceId.ToString(), row.DedupeKey);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    // ---------------------------------------------------------------------
    // Idempotência: sequencial e em paralelo, pelo índice único parcial.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Running_the_job_twice_sequentially_or_in_parallel_never_duplicates()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-idem-org");
        var emailP = UniqueEmail($"{Prefix}-idem-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailP);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            await RunJobAsync(factory);
            await RunJobAsync(factory);
            Assert.Single(await ReadForUserAsync(factory, orgId, NotificationTypes.MatchReminder));
            Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.MatchReminder));

            // Dois disparos simultâneos (duas execuções do job, como dois servidores).
            var second = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(1));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, second.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await Task.WhenAll(RunJobAsync(factory), RunJobAsync(factory), RunJobAsync(factory));

            var orgRows = await ReadForUserAsync(factory, orgId, NotificationTypes.MatchReminder);
            var playerRows = await ReadForUserAsync(factory, playerId, NotificationTypes.MatchReminder);
            Assert.Equal(2, orgRows.Count);
            Assert.Equal(2, playerRows.Count);
            Assert.Equal(2, orgRows.Select(r => r.DedupeKey).Distinct().Count());
            Assert.Equal(new[] { fixture.OccurrenceId.ToString(), second.OccurrenceId.ToString() }.Order(), orgRows.Select(r => r.DedupeKey!).Order());
        }
        finally
        {
            await CleanupAllAsync(factory, new[] { emailOrg, emailP });
        }
    }

    [Fact]
    public async Task Occurrence_created_less_than_three_hours_ahead_is_reminded_exactly_once()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-late-org");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);

            var body = MatchCreationTests.ValidBody();
            var start = now.AddHours(1);
            body["startsAt"] = start;
            body["endsAt"] = start.AddHours(2);
            using (var created = await MatchCreationTests.PostMatchAsync(client, body, orgToken))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            await RunJobAsync(factory);
            await RunJobAsync(factory);

            var row = Assert.Single(await ReadForUserAsync(factory, orgId, NotificationTypes.MatchReminder));
            Assert.NotNull(row.DedupeKey);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    // ---------------------------------------------------------------------
    // Antecedência configurável.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Lead_hours_setting_controls_the_window()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now), reminderLeadHours: "1");
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-lead-org");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var tooFar = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2));
            var inside = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddMinutes(30));

            await RunJobAsync(factory);

            var row = Assert.Single(await ReadForUserAsync(factory, orgId, NotificationTypes.MatchReminder));
            Assert.Equal(inside.OccurrenceId.ToString(), row.DedupeKey);
            Assert.NotEqual(tooFar.OccurrenceId.ToString(), row.DedupeKey);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    // ---------------------------------------------------------------------
    // Registro no container.
    // ---------------------------------------------------------------------

    [Fact]
    public void Send_match_reminders_job_is_registered_in_the_container()
    {
        using var factory = new NotificationTestFactory();
        using var scope = factory.Services.CreateScope();

        var job = scope.ServiceProvider.GetService<SendMatchRemindersJob>();

        Assert.NotNull(job);
    }

    // ---------------------------------------------------------------------
    // Auxiliares.
    // ---------------------------------------------------------------------

    /// <summary>Executa o job pelo container (escopo novo, como o Hangfire faria).</summary>
    private static async Task RunJobAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<SendMatchRemindersJob>();
        await job.ExecuteAsync(CancellationToken.None);
    }

    private static async Task CleanupAllAsync(WebApplicationFactory<Program> factory, IEnumerable<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }
}
