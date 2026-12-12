using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Notifications;
using Fecha11.Modules.Chat.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Chat.ChatMessagesTests;

namespace Fecha11.Api.Tests.Chat;

/// <summary>Aviso agregado do chat (spec 0026, D5): um aviso por destinatário até ele abrir o chat; só feed e push.</summary>
public sealed class ChatNoticeTests
{
    private static async Task SendAsync(HttpClient client, Setup s, User user, string text)
    {
        using var response = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), user.Token, new { text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task OpenAsync(HttpClient client, Setup s, User user)
    {
        using var response = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), user.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<int> NoticesAsync(WebApplicationFactory<Program> factory, User user) =>
        NotificationTestSupport.CountAsync(factory, user.Id, NotificationTypes.MatchChatMessages);

    private static async Task AgeSeenAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<ChatReadState>().Where(x => x.OccurrenceId == occurrenceId)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.LastSeenAt, DateTimeOffset.UtcNow.AddMinutes(-5)));
    }

    private static async Task CleanupAllAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var ids = await db.Users.Where(u => emails.Select(e => e.ToUpperInvariant()).Contains(u.NormalizedUserName!)).Select(u => u.Id).ToListAsync();
            await NotificationTestSupport.DeleteForUsersAsync(factory, ids);
        }

        foreach (var email in emails)
        {
            await Fecha11.Api.Tests.Matches.MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task One_notice_per_recipient_until_chat_is_opened_then_again_after_it()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);

            await SendAsync(client, s, s.Member, "primeira");
            await SendAsync(client, s, s.Member, "segunda");

            Assert.Equal(1, await NoticesAsync(factory, s.Organizer));
            Assert.Equal(0, await NoticesAsync(factory, s.Member));
            Assert.Equal(0, await NoticesAsync(factory, s.Outsider));

            // Abrir o chat zera o aviso; passada a janela de leitura, a próxima mensagem avisa de novo.
            await OpenAsync(client, s, s.Organizer);
            await SendAsync(client, s, s.Member, "terceira");
            Assert.Equal(1, await NoticesAsync(factory, s.Organizer));

            await AgeSeenAsync(factory, s.OccurrenceId);
            await SendAsync(client, s, s.Member, "quarta");
            Assert.Equal(2, await NoticesAsync(factory, s.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Notice_carries_no_text_no_author_and_skips_email()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            await SendAsync(client, s, s.Member, "segredo da escalação");

            var row = Assert.Single(await NotificationTestSupport.ReadForUserAsync(factory, s.Organizer.Id, NotificationTypes.MatchChatMessages));
            Assert.Equal(s.MatchId.ToString(), row.Payload["matchId"]);
            Assert.DoesNotContain("segredo", JsonSerializer.Serialize(row.Payload));
            Assert.DoesNotContain(s.Member.Id.ToString(), JsonSerializer.Serialize(row.Payload));

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var stored = await db.Set<Notification>().AsNoTracking().SingleAsync(n => n.Id == row.Id);
            Assert.Equal(NotificationEmailStatus.Skipped, stored.EmailStatus);
            Assert.Equal(NotificationPushStatus.Pending, stored.PushStatus);

            using var feed = await NotificationTestSupport.GetAsync(factory.CreateClient(), NotificationTestSupport.FeedPath, s.Organizer.Token);
            var raw = await feed.Content.ReadAsStringAsync();
            Assert.Contains("Novas mensagens em", raw);
            Assert.Contains($"/matches/{s.MatchId}?occurrenceId={s.OccurrenceId}#chat", raw);
            Assert.DoesNotContain("segredo", raw);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Organizer_message_notifies_confirmed_members_but_never_pending_waitlisted_or_author()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            var pending = await UserAsync(factory, client, emails, "pend");
            await Fecha11.Api.Tests.Matches.ReservationTestSupport.AddReservationAsync(factory, s.OccurrenceId, pending.Id, MatchReservationStatus.Pending);

            await SendAsync(client, s, s.Organizer, "oi pessoal");

            Assert.Equal(1, await NoticesAsync(factory, s.Member));
            Assert.Equal(0, await NoticesAsync(factory, s.Organizer));
            Assert.Equal(0, await NoticesAsync(factory, pending));
            Assert.Equal(0, await NoticesAsync(factory, s.Outsider));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Concurrent_sends_produce_a_single_notice_per_recipient()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            await Task.WhenAll(Enumerable.Range(0, 6).Select(i => SendAsync(client, s, s.Member, $"c{i}")));

            Assert.Equal(1, await NoticesAsync(factory, s.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Rejected_message_creates_no_notice()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            using var response = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text = "  " });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            Assert.Equal(0, await NoticesAsync(factory, s.Organizer));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }
}
