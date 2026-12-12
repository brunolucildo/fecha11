using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Notifications;
using Fecha11.Modules.Achievements.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Achievements;

/// <summary>
/// Notificação <c>BadgeUnlocked</c> (spec 0023, R5, ADR 0027): uma por avaliação (agregada quando são vários
/// emblemas), atômica com a concessão, sem nomes no payload e renderizada nos três canais.
/// </summary>
public sealed class BadgeNotificationTests
{
    private const string Prefix = "badgentf";
    private const string BadgesPath = "/api/v1/me/badges";

    private static DateTimeOffset Past(int daysAgo) => DateTimeOffset.UtcNow.AddDays(-daysAgo).AddHours(-5);

    private static async Task PlayAsync(NotificationTestFactory factory, Guid organizerId, Guid playerId, int games, int firstDaysAgo)
    {
        for (var i = 0; i < games; i++)
        {
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, 10, startsAt: Past(firstDaysAgo - i));
            await ReservationTestSupport.AddReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
        }
    }

    private static async Task<HttpStatusCode> OpenBadgesAsync(HttpClient client, string token)
    {
        using var response = await GetAsync(client, BadgesPath, token);
        return response.StatusCode;
    }

    private static async Task<List<JsonElement>> FeedAsync(HttpClient client, string token)
    {
        using var json = await GetJsonAsync(client, FeedPath, token);
        return json.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    [Fact]
    public async Task One_new_badge_creates_one_notification_with_only_the_badge_id_and_none_on_the_second_call()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-one-org");
        var emailPlayer = UniqueEmail($"{Prefix}-one-pl");
        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await PlayAsync(factory, orgId, playerId, 1, 10);

            Assert.Equal(HttpStatusCode.OK, await OpenBadgesAsync(client, token));
            Assert.Equal(HttpStatusCode.OK, await OpenBadgesAsync(client, token));

            var rows = await ReadForUserAsync(factory, playerId, NotificationTypes.BadgeUnlocked);
            var row = Assert.Single(rows);
            Assert.Equal(["badgeId"], row.Payload.Keys.ToArray());
            Assert.Equal("FirstMatch", row.Payload["badgeId"]);

            var feed = Assert.Single(await FeedAsync(client, token));
            Assert.Equal("Você conquistou o emblema 1ª partida", feed.GetProperty("text").GetString());
            Assert.Equal("/perfil", feed.GetProperty("link").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Several_badges_at_once_create_one_aggregated_notification_and_a_later_badge_creates_another()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-many-org");
        var emailPlayer = UniqueEmail($"{Prefix}-many-pl");
        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await PlayAsync(factory, orgId, playerId, 5, 30);

            Assert.Equal(HttpStatusCode.OK, await OpenBadgesAsync(client, token));

            var first = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.BadgeUnlocked));
            Assert.Equal(["badgeCount"], first.Payload.Keys.ToArray());
            Assert.Equal("2", first.Payload["badgeCount"]);

            await PlayAsync(factory, orgId, playerId, 5, 20);
            Assert.Equal(HttpStatusCode.OK, await OpenBadgesAsync(client, token));

            var rows = await ReadForUserAsync(factory, playerId, NotificationTypes.BadgeUnlocked);
            Assert.Equal(2, rows.Count);
            Assert.Equal("TenMatches", rows[1].Payload["badgeId"]);

            var texts = (await FeedAsync(client, token)).Select(item => item.GetProperty("text").GetString()).ToList();
            Assert.Equal(["Você conquistou o emblema 10 partidas", "Você conquistou 2 emblemas"], texts);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Parallel_openings_create_a_single_notification()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-par-org");
        var emailPlayer = UniqueEmail($"{Prefix}-par-pl");
        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await PlayAsync(factory, orgId, playerId, 1, 10);

            var statuses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => OpenBadgesAsync(client, token)));

            Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
            Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.BadgeUnlocked));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Failing_notification_insert_rolls_back_the_badge_grant()
    {
        await using var factory = new NotificationTestFactory(faultyPublisher: true);
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-atom-org");
        var emailPlayer = UniqueEmail($"{Prefix}-atom-pl");
        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await PlayAsync(factory, orgId, playerId, 1, 10);

            Assert.Equal(HttpStatusCode.InternalServerError, await OpenBadgesAsync(client, token));

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(0, await db.Set<UserBadge>().CountAsync(badge => badge.UserId == playerId));
            Assert.Equal(0, await CountAsync(factory, playerId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    private static Notification Build(Guid userId, Dictionary<string, string> payload) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = NotificationTypes.BadgeUnlocked,
        PayloadJson = JsonSerializer.Serialize(payload),
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Push_and_email_render_single_aggregated_and_unknown_badges_with_a_profile_link()
    {
        await using var factory = new NotificationTestFactory();
        using var scope = factory.Services.CreateScope();
        var push = scope.ServiceProvider.GetRequiredService<NotificationPushRenderer>();
        var email = scope.ServiceProvider.GetRequiredService<NotificationEmailRenderer>();
        var baseUrl = scope.ServiceProvider.GetRequiredService<Fecha11.Modules.Notifications.Infrastructure.EmailSending.NotificationEmailOptions>().FrontendBaseUrl;
        var user = Guid.NewGuid();

        List<Notification> items =
        [
            Build(user, new() { [NotificationDataKeys.BadgeId] = "FirstMatch" }),
            Build(user, new() { [NotificationDataKeys.BadgeCount] = "3" }),
            Build(user, new() { [NotificationDataKeys.BadgeId] = "NaoExiste" }),
        ];

        var pushes = await push.RenderAsync(items, CancellationToken.None);
        Assert.Equal(("Novo emblema", "Você conquistou: 1ª partida."), (pushes[0]!.Title, pushes[0]!.Body));
        Assert.Equal(("Novos emblemas", "Você conquistou 3 emblemas."), (pushes[1]!.Title, pushes[1]!.Body));
        Assert.Equal(("Novo emblema", "Você conquistou um novo emblema."), (pushes[2]!.Title, pushes[2]!.Body));
        Assert.All(pushes, p => Assert.Equal("/perfil", p!.Url));

        var emails = await email.RenderAsync(items, CancellationToken.None);
        Assert.Equal("Você conquistou o emblema 1ª partida", emails[0]!.Subject);
        Assert.Equal("Você conquistou 3 emblemas", emails[1]!.Subject);
        Assert.Equal("Você conquistou um novo emblema", emails[2]!.Subject);
        Assert.All(emails, e =>
        {
            Assert.Contains("Ver meus emblemas", e!.TextBody);
            Assert.Contains($"{baseUrl}/perfil", e.TextBody);
            Assert.Contains($"{baseUrl}/perfil", e.HtmlBody);
            Assert.DoesNotContain("partida em que você está", e.TextBody);
        });
    }
}
