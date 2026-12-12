using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Notifications;
using Fecha11.Modules.Messages.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Messages.ConversationsTests;

namespace Fecha11.Api.Tests.Messages;

/// <summary>Aviso agregado e não lidas das mensagens diretas (spec 0027, R9): um aviso por conversa até abrir; só feed e push.</summary>
public sealed class DirectMessageNoticeTests
{
    private static Task<int> NoticesAsync(WebApplicationFactory<Program> factory, User user) =>
        NotificationTestSupport.CountAsync(factory, user.Id, NotificationTypes.DirectMessage);

    private static async Task AgeSeenAsync(WebApplicationFactory<Program> factory, Guid conversationId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<ConversationReadState>().Where(x => x.ConversationId == conversationId)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.LastSeenAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
    }

    private static async Task<HttpResponseMessage> OpenAsync(HttpClient client, User user, Guid id, string query = "")
    {
        var response = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages{query}", user.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    private static async Task CleanupAllAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var upper = emails.Select(e => e.ToUpperInvariant()).ToList();
            var ids = await db.Users.Where(u => upper.Contains(u.NormalizedUserName!)).Select(u => u.Id).ToListAsync();
            await NotificationTestSupport.DeleteForUsersAsync(factory, ids);
        }

        await CleanupAsync(factory, emails);
    }

    [Fact]
    public async Task One_notice_per_conversation_until_opened_then_again_after_the_quiet_window()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });

            await SendAsync(client, w.Participant, id, "primeira");
            await SendAsync(client, w.Participant, id, "segunda");
            Assert.Equal(1, await NoticesAsync(factory, w.Organizer));
            Assert.Equal(0, await NoticesAsync(factory, w.Participant));
            Assert.Equal(0, await NoticesAsync(factory, w.Stranger));

            (await OpenAsync(client, w.Organizer, id)).Dispose();
            await SendAsync(client, w.Participant, id, "terceira");
            Assert.Equal(1, await NoticesAsync(factory, w.Organizer));

            await AgeSeenAsync(factory, id);
            await SendAsync(client, w.Participant, id, "quarta");
            Assert.Equal(2, await NoticesAsync(factory, w.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Notice_has_no_text_skips_email_keeps_push_and_feed_links_to_the_conversation()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            await NotificationTestSupport.SetFullNameAsync(factory, w.Participant.Id, "Rafael Mendes");
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            await SendAsync(client, w.Participant, id, "segredo da escalação");

            var row = Assert.Single(await NotificationTestSupport.ReadForUserAsync(factory, w.Organizer.Id, NotificationTypes.DirectMessage));
            var payload = JsonSerializer.Serialize(row.Payload);
            Assert.DoesNotContain("segredo", payload);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var stored = await db.Set<Notification>().AsNoTracking().SingleAsync(n => n.Id == row.Id);
            Assert.Equal(NotificationEmailStatus.Skipped, stored.EmailStatus);
            Assert.Equal(NotificationPushStatus.Pending, stored.PushStatus);

            using var feed = await NotificationTestSupport.GetAsync(factory.CreateClient(), NotificationTestSupport.FeedPath, w.Organizer.Token);
            var raw = await feed.Content.ReadAsStringAsync();
            Assert.Contains("Nova mensagem de Rafael M.", raw);
            Assert.Contains($"/mensagens/{id}", raw);
            Assert.DoesNotContain("segredo", raw);
            Assert.DoesNotContain("conversationId", raw);
            Assert.DoesNotContain(w.Participant.Id.ToString(), raw);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Two_conversations_in_the_same_unit_of_work_each_get_their_own_notice()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var second = await UserAsync(factory, client, emails, "par2");
            await ReservationTestSupport.AddReservationAsync(factory, w.OccurrenceId, second.Id, MatchReservationStatus.Confirmed);

            var one = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var two = await StartAsync(client, second, new { kind = "MatchOrganizer", matchId = w.MatchId });
            Assert.NotEqual(one, two);

            await Task.WhenAll(SendAsync(client, w.Participant, one, "a"), SendAsync(client, second, two, "b"));

            Assert.Equal(2, await NoticesAsync(factory, w.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Rejected_blocked_or_concurrent_sends_never_duplicate_or_create_a_notice()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });

            using var invalid = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = " " });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Equal(0, await NoticesAsync(factory, w.Organizer));

            Assert.Equal(HttpStatusCode.NoContent, (await CallAsync(client, HttpMethod.Put, $"{BasePath}/{id}/block", w.Organizer.Token)).StatusCode);
            using var blocked = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "oi" });
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal(0, await NoticesAsync(factory, w.Organizer));

            Assert.Equal(HttpStatusCode.NoContent, (await CallAsync(client, HttpMethod.Delete, $"{BasePath}/{id}/block", w.Organizer.Token)).StatusCode);
            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => SendAsync(client, w.Participant, id, $"c{i}")));
            Assert.Equal(1, await NoticesAsync(factory, w.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unread_flag_follows_what_the_reader_has_seen_and_older_pages_do_not_regress_it()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var first = await SendAsync(client, w.Participant, id, "um");
            await SendAsync(client, w.Participant, id, "dois");

            async Task<bool> UnreadAsync(User user)
            {
                using var list = await CallAsync(client, HttpMethod.Get, BasePath, user.Token);
                return (await JsonAsync(list)).GetProperty("items")[0].GetProperty("unread").GetBoolean();
            }

            Assert.True(await UnreadAsync(w.Organizer));
            Assert.False(await UnreadAsync(w.Participant));

            (await OpenAsync(client, w.Organizer, id)).Dispose();
            Assert.False(await UnreadAsync(w.Organizer));

            // Uma página antiga não regride o que já foi lido.
            (await OpenAsync(client, w.Organizer, id, $"?before={first + 1}")).Dispose();
            Assert.False(await UnreadAsync(w.Organizer));

            // Mensagem nova volta a ficar não lida; o polling por cursor a marca como lida.
            var third = await SendAsync(client, w.Participant, id, "tres");
            Assert.True(await UnreadAsync(w.Organizer));
            (await OpenAsync(client, w.Organizer, id, $"?after={third - 1}")).Dispose();
            Assert.False(await UnreadAsync(w.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }
}
