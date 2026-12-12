using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.PushSending;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>Host de integração da spec 0020 (fatia 3): Development, Hangfire sem servidor e lote configurável.</summary>
public sealed class PushJobTestFactory(string? batchSize = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        if (batchSize is not null)
        {
            builder.UseSetting("Notifications:PushBatchSize", batchSize);
        }
    }
}

/// <summary>
/// Testes do job de Web Push (spec 0020) contra o Postgres real e o
/// <see cref="FakeWebPushSender"/>: um push por dispositivo e por tipo, texto
/// seguro, falhas por dispositivo (404/410, permanente, transitória), expiração,
/// órfãos, concorrência (SKIP LOCKED), cancelamento e endpoints de dev.
/// </summary>
public sealed class SendNotificationPushesJobTests
{
    private const string Prefix = "not-pjob";

    [Theory]
    [InlineData(NotificationTypes.ReservationRequested)]
    [InlineData(NotificationTypes.ReservationApproved)]
    [InlineData(NotificationTypes.ReservationRejected)]
    [InlineData(NotificationTypes.ReservationCancelledByParticipant)]
    [InlineData(NotificationTypes.ReservationRemoved)]
    [InlineData(NotificationTypes.MatchUpdated)]
    [InlineData(NotificationTypes.MatchCancelled)]
    [InlineData(NotificationTypes.MatchReminder)]
    [InlineData(NotificationTypes.WaitlistInvited)]
    public async Task Each_type_sends_one_safe_push_per_device(string type)
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-type");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5);
            var devices = new[] { await AddSubscriptionAsync(factory, userId), await AddSubscriptionAsync(factory, userId) };
            var id = await InsertRowAsync(factory, userId, type, fixture);

            await RunJobAsync(factory);

            var row = await ReadByIdAsync(factory, id);
            Assert.Equal(NotificationPushStatus.Sent, row.PushStatus);
            Assert.Equal((short)1, row.PushAttempts);
            Assert.NotNull(row.PushSentAt);

            var fake = factory.Services.GetRequiredService<FakeWebPushSender>();
            foreach (var endpoint in devices)
            {
                var push = Assert.Single(fake.GetForEndpoint(endpoint));
                using var json = JsonDocument.Parse(push.PayloadJson);
                var root = json.RootElement;
                Assert.Equal(
                    new[] { "body", "tag", "title", "url" },
                    root.EnumerateObject().Select(p => p.Name).Order().ToArray());
                Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
                Assert.Contains("Fixture", root.GetProperty("body").GetString(), StringComparison.Ordinal);
                Assert.Equal(id.ToString(), root.GetProperty("tag").GetString());
                var url = root.GetProperty("url").GetString()!;
                Assert.StartsWith("/", url, StringComparison.Ordinal);
                Assert.DoesNotContain("//", url, StringComparison.Ordinal);
                Assert.True(push.PayloadJson.Length < 1000);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task User_without_subscription_is_skipped_with_zero_sender_calls()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-nodev");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Skipped, (await ReadByIdAsync(factory, id)).PushStatus);
            Assert.Empty(factory.Services.GetRequiredService<FakeWebPushSender>().GetAll());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Gone_subscription_is_deleted_and_item_skipped()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-gone");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = await AddSubscriptionAsync(factory, userId);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);
            factory.Services.GetRequiredService<FakeWebPushSender>().FailWith = t => t.Endpoint == endpoint ? WebPushResult.Gone : WebPushResult.Sent;

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Skipped, (await ReadByIdAsync(factory, id)).PushStatus);
            Assert.Empty(await ReadSubscriptionsAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task One_gone_device_and_one_ok_device_sends_and_deletes_only_the_dead_one()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-mixed");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var dead = await AddSubscriptionAsync(factory, userId);
            var alive = await AddSubscriptionAsync(factory, userId);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);
            var fake = factory.Services.GetRequiredService<FakeWebPushSender>();
            fake.FailWith = t => t.Endpoint == dead ? WebPushResult.Gone : WebPushResult.Sent;

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Sent, (await ReadByIdAsync(factory, id)).PushStatus);
            Assert.Single(fake.GetForEndpoint(alive));
            Assert.Equal(alive, Assert.Single(await ReadSubscriptionsAsync(factory, userId)).Endpoint);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Permanent_refusal_fails_without_retry_and_keeps_the_subscription()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-perm");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);
            factory.Services.GetRequiredService<FakeWebPushSender>().FailWith = _ => WebPushResult.Permanent;

            await RunJobAsync(factory);

            var row = await ReadByIdAsync(factory, id);
            Assert.Equal(NotificationPushStatus.Failed, row.PushStatus);
            Assert.Equal((short)1, row.PushAttempts);
            Assert.Single(await ReadSubscriptionsAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Transient_failure_retries_with_backoff_until_three_attempts_then_fails()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-trans");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);
            var fake = factory.Services.GetRequiredService<FakeWebPushSender>();
            fake.FailWith = _ => WebPushResult.Transient;

            await RunJobAsync(factory);
            var first = await ReadByIdAsync(factory, id);
            Assert.Equal(NotificationPushStatus.Pending, first.PushStatus);
            Assert.Equal((short)1, first.PushAttempts);
            Assert.NotNull(first.PushNextAttemptAt);
            Assert.True(first.PushNextAttemptAt > DateTimeOffset.UtcNow);

            // Antes da espera, nada é reenviado.
            await RunJobAsync(factory);
            Assert.Equal((short)1, (await ReadByIdAsync(factory, id)).PushAttempts);

            await SetNextAttemptAsync(factory, id, DateTimeOffset.UtcNow.AddSeconds(-1));
            await RunJobAsync(factory);
            Assert.Equal((short)2, (await ReadByIdAsync(factory, id)).PushAttempts);

            await SetNextAttemptAsync(factory, id, DateTimeOffset.UtcNow.AddSeconds(-1));
            await RunJobAsync(factory);
            var last = await ReadByIdAsync(factory, id);
            Assert.Equal(NotificationPushStatus.Failed, last.PushStatus);
            Assert.Equal((short)3, last.PushAttempts);
            Assert.Empty(fake.GetAll());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Endpoint_outside_the_allowlist_is_never_called_and_is_deleted()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-allow");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId, "https://evil.example.com/push/abc");
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Skipped, (await ReadByIdAsync(factory, id)).PushStatus);
            Assert.Empty(factory.Services.GetRequiredService<FakeWebPushSender>().GetAll());
            Assert.Empty(await ReadSubscriptionsAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Old_pending_orphans_and_legacy_rows_follow_the_outbox_rules()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-ttl");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            var old = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, createdAt: DateTimeOffset.UtcNow.AddHours(-7));
            var orphan = await InsertRowAsync(
                factory,
                userId,
                NotificationTypes.ReservationRejected,
                status: NotificationPushStatus.Sending,
                claimedAt: DateTimeOffset.UtcNow.AddMinutes(-20));
            var legacy = await InsertRowAsync(factory, userId, NotificationTypes.MatchUpdated, status: NotificationPushStatus.None);

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Skipped, (await ReadByIdAsync(factory, old)).PushStatus);
            Assert.Equal(NotificationPushStatus.Failed, (await ReadByIdAsync(factory, orphan)).PushStatus);
            Assert.Equal(NotificationPushStatus.None, (await ReadByIdAsync(factory, legacy)).PushStatus);
            Assert.Empty(factory.Services.GetRequiredService<FakeWebPushSender>().GetAll());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Reminder_of_an_already_started_occurrence_is_skipped()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-started");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
                factory,
                userId,
                totalCapacity: 5,
                startsAt: DateTimeOffset.UtcNow.AddMinutes(-30));
            var id = await InsertRowAsync(factory, userId, NotificationTypes.MatchReminder, fixture);

            await RunJobAsync(factory);

            Assert.Equal(NotificationPushStatus.Skipped, (await ReadByIdAsync(factory, id)).PushStatus);
            Assert.Empty(factory.Services.GetRequiredService<FakeWebPushSender>().GetAll());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Concurrent_runs_send_each_notification_exactly_once()
    {
        await using var factory = new PushJobTestFactory(batchSize: "5");
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-conc");
        const int total = 30;

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = await AddSubscriptionAsync(factory, userId);
            for (var i = 0; i < total; i++)
            {
                await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, createdAt: DateTimeOffset.UtcNow.AddSeconds(-total + i));
            }

            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RunJobAsync(factory)));
            for (var i = 0; i < 6; i++)
            {
                await RunJobAsync(factory);
            }

            var fake = factory.Services.GetRequiredService<FakeWebPushSender>();
            Assert.Equal(total, fake.GetForEndpoint(endpoint).Count);
            Assert.Equal(total, fake.GetForEndpoint(endpoint).Select(p => p.PayloadJson).Distinct().Count());
            foreach (var row in await ReadAllForUserAsync(factory, userId))
            {
                Assert.Equal(NotificationPushStatus.Sent, row.PushStatus);
                Assert.Equal((short)1, row.PushAttempts);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancellation_releases_untried_items_to_pending_without_spending_an_attempt()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-cancel");
        using var cts = new CancellationTokenSource();

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            for (var i = 0; i < 3; i++)
            {
                await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, createdAt: DateTimeOffset.UtcNow.AddSeconds(-10 + i));
            }

            factory.Services.GetRequiredService<FakeWebPushSender>().FailWith = _ =>
            {
                cts.Cancel();
                return WebPushResult.Sent;
            };

            using (var scope = factory.Services.CreateScope())
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => scope.ServiceProvider.GetRequiredService<SendNotificationPushesJob>().ExecuteAsync(cts.Token));
            }

            var rows = (await ReadAllForUserAsync(factory, userId)).OrderBy(r => r.CreatedAt).ToList();
            Assert.Equal(NotificationPushStatus.Sent, rows[0].PushStatus);
            Assert.All(rows.Skip(1), r =>
            {
                Assert.Equal(NotificationPushStatus.Pending, r.PushStatus);
                Assert.Equal((short)0, r.PushAttempts);
            });
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Match_name_is_sanitized_truncated_and_never_leaks_the_address()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-name");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = await AddSubscriptionAsync(factory, userId);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                var name = "Racha\r\ndo\tZé " + new string('x', 80);
                await db.Set<Match>().Where(m => m.Id == fixture.MatchId)
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.Name, name));
            }

            await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, fixture);
            await RunJobAsync(factory);

            var push = Assert.Single(factory.Services.GetRequiredService<FakeWebPushSender>().GetForEndpoint(endpoint));
            using var json = JsonDocument.Parse(push.PayloadJson);
            var body = json.RootElement.GetProperty("body").GetString()!;
            Assert.Contains("Racha do Zé xxx", body, StringComparison.Ordinal);
            Assert.DoesNotContain('\n', body);
            Assert.DoesNotContain('\t', body);
            Assert.Contains("…", body, StringComparison.Ordinal);
            Assert.DoesNotContain(new string('x', 70), body, StringComparison.Ordinal);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Date_and_time_are_rendered_in_sao_paulo_time()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-tz");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = await AddSubscriptionAsync(factory, userId);
            var startsAt = new DateTimeOffset(DateTime.UtcNow.Year + 1, 6, 15, 22, 30, 0, TimeSpan.Zero);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5, startsAt: startsAt);
            await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, fixture);

            await RunJobAsync(factory);

            var push = Assert.Single(factory.Services.GetRequiredService<FakeWebPushSender>().GetForEndpoint(endpoint));
            Assert.Contains("15/06 às 19:30", push.PayloadJson, StringComparison.Ordinal);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Dev_endpoints_run_the_job_and_expose_the_last_push_in_development_only()
    {
        await using var factory = new PushJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-dev");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await AddSubscriptionAsync(factory, userId);
            await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);

            using (var missing = await client.GetAsync($"/api/v1/dev/last-push?userId={userId}"))
            {
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            }

            using (var run = await client.PostAsync("/api/v1/dev/run-notification-pushes", null))
            {
                Assert.Equal(HttpStatusCode.NoContent, run.StatusCode);
            }

            using var last = await client.GetAsync($"/api/v1/dev/last-push?userId={userId}");
            Assert.Equal(HttpStatusCode.OK, last.StatusCode);
            Assert.Contains("title", await last.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }

        await using var production = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var prodClient = production.CreateClient();
        using var prodRun = await prodClient.PostAsync("/api/v1/dev/run-notification-pushes", null);
        Assert.Equal(HttpStatusCode.NotFound, prodRun.StatusCode);
        using var prodLast = await prodClient.GetAsync($"/api/v1/dev/last-push?userId={Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, prodLast.StatusCode);
    }

    [Theory]
    [InlineData(404, WebPushResult.Gone)]
    [InlineData(410, WebPushResult.Gone)]
    [InlineData(400, WebPushResult.Permanent)]
    [InlineData(401, WebPushResult.Permanent)]
    [InlineData(403, WebPushResult.Permanent)]
    [InlineData(413, WebPushResult.Permanent)]
    [InlineData(429, WebPushResult.Transient)]
    [InlineData(500, WebPushResult.Transient)]
    [InlineData(503, WebPushResult.Transient)]
    [InlineData(302, WebPushResult.Permanent)]
    public void Provider_status_codes_are_classified(int status, WebPushResult expected) =>
        Assert.Equal(expected, LibWebPushSender.Classify((HttpStatusCode)status));

    // ---------------------------------------------------------------------
    // Auxiliares.
    // ---------------------------------------------------------------------

    private static async Task RunJobAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SendNotificationPushesJob>().ExecuteAsync(CancellationToken.None);
    }

    private static async Task<string> AddSubscriptionAsync(WebApplicationFactory<Program> factory, Guid userId, string? endpoint = null)
    {
        endpoint ??= PushSubscriptionApiTests.NewEndpoint();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<PushSubscription>().Add(new PushSubscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Endpoint = endpoint,
            P256dh = "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM",
            Auth = "tBHItJI5svbpez7KI4CCXg",
            CreatedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return endpoint;
    }

    private static async Task<Guid> InsertRowAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string type,
        ReservationTestSupport.Fixture? fixture = null,
        NotificationPushStatus status = NotificationPushStatus.Pending,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? claimedAt = null)
    {
        var payload = new Dictionary<string, string>();
        if (fixture is not null)
        {
            payload["matchId"] = fixture.MatchId.ToString();
            payload["occurrenceId"] = fixture.OccurrenceId.ToString();
        }

        var id = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Notification>().Add(new Notification
        {
            Id = id,
            UserId = userId,
            Type = type,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
            PushStatus = status,
            PushClaimedAt = claimedAt,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<Notification> ReadByIdAsync(WebApplicationFactory<Program> factory, Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>().AsNoTracking().SingleAsync(n => n.Id == id);
    }

    private static async Task<List<Notification>> ReadAllForUserAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>().AsNoTracking().Where(n => n.UserId == userId).ToListAsync();
    }

    private static async Task<List<PushSubscription>> ReadSubscriptionsAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<PushSubscription>().AsNoTracking().Where(s => s.UserId == userId).ToListAsync();
    }

    private static async Task SetNextAttemptAsync(WebApplicationFactory<Program> factory, Guid id, DateTimeOffset when)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Notification>().Where(n => n.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.PushNextAttemptAt, when));
    }
}
