using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.EmailSending;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Fundação do canal de push (spec 0020, fatia 1): estado de outbox
/// (<c>PushStatus</c>/<c>PushAttempts</c>) gravado pelo publisher e pelo job de
/// lembrete, linhas legadas em <c>None</c> e a tabela <c>PushSubscriptions</c>
/// (endpoint único, FK para o usuário).
/// </summary>
public sealed class NotificationPushOutboxFoundationTests
{
    private const string Prefix = "not-psh";

    [Fact]
    public async Task Publisher_writes_push_status_pending_and_zero_attempts()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-pub-org");
        var emailPlayer = UniqueEmail($"{Prefix}-pub-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);

            using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
            {
                Assert.Equal("Pending", (await ReservationTestSupport.ReadOutcomeAsync(response)).ReservationStatus);
            }

            var row = Assert.Single(await ReadEntitiesAsync(factory, orgId, NotificationTypes.ReservationRequested));
            Assert.Equal(NotificationPushStatus.Pending, row.PushStatus);
            Assert.Equal((short)0, row.PushAttempts);
            Assert.Null(row.PushSentAt);
            Assert.Null(row.PushClaimedAt);
            Assert.Null(row.PushNextAttemptAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Match_reminder_job_writes_push_status_pending()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-job-org");
        var emailPlayer = UniqueEmail($"{Prefix}-job-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            using (var scope = factory.Services.CreateScope())
            {
                var job = scope.ServiceProvider.GetRequiredService<SendMatchRemindersJob>();
                await job.ExecuteAsync(CancellationToken.None);
            }

            foreach (var userId in new[] { orgId, playerId })
            {
                var row = Assert.Single(await ReadEntitiesAsync(factory, userId, NotificationTypes.MatchReminder));
                Assert.Equal(NotificationPushStatus.Pending, row.PushStatus);
                Assert.Equal((short)0, row.PushAttempts);
                Assert.Equal((short)1, (short)row.PushStatus);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Legacy_row_inserted_without_push_status_defaults_to_none()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-legacy");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = Guid.NewGuid();
            const string payloadJson = "{}";
            var type = NotificationTypes.ReservationApproved;
            var createdAt = DateTimeOffset.UtcNow;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO "Notifications" ("Id", "UserId", "Type", "PayloadJson", "DedupeKey", "ReadAt", "CreatedAt")
                    VALUES ({id}, {userId}, {type}, {payloadJson}::jsonb, NULL, NULL, {createdAt})
                    """);
            }

            var row = Assert.Single(await ReadEntitiesAsync(factory, userId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationPushStatus.None, row.PushStatus);
            Assert.Equal((short)0, row.PushAttempts);
            Assert.Null(row.PushSentAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Push_subscriptions_table_enforces_unique_endpoint_and_user_foreign_key()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-sub");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}";

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            db.Set<PushSubscription>().Add(NewSubscription(userId, endpoint));
            await db.SaveChangesAsync();

            db.Set<PushSubscription>().Add(NewSubscription(userId, endpoint));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            db.Set<PushSubscription>().Add(NewSubscription(Guid.NewGuid(), $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            await db.Set<PushSubscription>().Where(s => s.UserId == userId).ExecuteDeleteAsync();
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    private static PushSubscription NewSubscription(Guid userId, string endpoint) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Endpoint = endpoint,
        P256dh = "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM",
        Auth = "tBHItJI5svbpez7KI4CCXg",
        CreatedAt = DateTimeOffset.UtcNow,
        LastSeenAt = DateTimeOffset.UtcNow,
    };

    private static async Task<List<Notification>> ReadEntitiesAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string type)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId && n.Type == type)
            .ToListAsync();
    }
}
