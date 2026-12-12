using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Messages.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Messages.ConversationsTests;

namespace Fecha11.Api.Tests.Messages;

/// <summary>Bloqueio, desbloqueio e denúncia de conversa (spec 0027, R4–R6; ADR 0031): sem revelar o bloqueio ao bloqueado e com evidência preservada.</summary>
public sealed class BlockAndReportTests
{
    private const string MessageNotSent = "https://fecha11.app/errors/message-not-sent";
    private const string BlockedByMe = "https://fecha11.app/errors/blocked-by-me";

    private static Task<HttpResponseMessage> BlockAsync(HttpClient client, User caller, Guid id) =>
        CallAsync(client, HttpMethod.Put, $"{BasePath}/{id}/block", caller.Token);

    private static Task<HttpResponseMessage> UnblockAsync(HttpClient client, User caller, Guid id) =>
        CallAsync(client, HttpMethod.Delete, $"{BasePath}/{id}/block", caller.Token);

    private static async Task<(World World, Guid ConversationId)> ConversationAsync(MessagesTestFactory factory, HttpClient client, List<string> emails)
    {
        var w = await WorldAsync(factory, client, emails);
        var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
        await SendAsync(client, w.Participant, id, "primeira");
        await SendAsync(client, w.Organizer, id, "resposta");
        return (w, id);
    }

    [Fact]
    public async Task Blocked_user_cannot_send_and_gets_a_generic_error_while_blocker_gets_an_explicit_one()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);

            using (var block = await BlockAsync(client, w.Organizer, id))
            {
                Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
            }

            using var blocked = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "oi?" });
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal(MessageNotSent, await ProblemTypeAsync(blocked));
            Assert.DoesNotContain("bloque", (await blocked.Content.ReadAsStringAsync()).ToLowerInvariant());

            using var blocker = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Organizer.Token, new { text = "e agora?" });
            Assert.Equal(HttpStatusCode.Conflict, blocker.StatusCode);
            Assert.Equal(BlockedByMe, await ProblemTypeAsync(blocker));

            // O bloqueio vem antes da validação do conteúdo.
            using var invalidWhileBlocked = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "" });
            Assert.Equal(HttpStatusCode.Conflict, invalidWhileBlocked.StatusCode);

            // Histórico continua legível para os dois.
            foreach (var user in new[] { w.Organizer, w.Participant })
            {
                using var read = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", user.Token);
                Assert.Equal(2, (await JsonAsync(read)).GetProperty("items").GetArrayLength());
            }
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Blocked_user_sees_the_same_conversation_state_as_before_the_block()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);

            async Task<string> SnapshotAsync()
            {
                using var read = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Participant.Token);
                var page = await JsonAsync(read);
                using var start = await CallAsync(client, HttpMethod.Post, BasePath, w.Participant.Token, new { kind = "MatchOrganizer", matchId = w.MatchId });
                using var list = await CallAsync(client, HttpMethod.Get, BasePath, w.Participant.Token);
                var item = (await JsonAsync(list)).GetProperty("items")[0];
                return $"{page.GetProperty("canWrite")}|{page.GetProperty("blockedByMe")}|{start.StatusCode}|{item.GetProperty("blockedByMe")}";
            }

            var before = await SnapshotAsync();
            using (var block = await BlockAsync(client, w.Organizer, id))
            {
                Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
            }

            Assert.Equal(before, await SnapshotAsync());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unblock_restores_sending_and_block_calls_are_idempotent_and_flag_only_the_blocker()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);

            using (var noop = await UnblockAsync(client, w.Organizer, id))
            {
                Assert.Equal(HttpStatusCode.NoContent, noop.StatusCode);
            }

            using (var first = await BlockAsync(client, w.Organizer, id))
            using (var second = await BlockAsync(client, w.Organizer, id))
            {
                Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
            }

            using (var read = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Organizer.Token))
            {
                var page = await JsonAsync(read);
                Assert.True(page.GetProperty("blockedByMe").GetBoolean());
                Assert.False(page.GetProperty("canWrite").GetBoolean());
            }

            using (var list = await CallAsync(client, HttpMethod.Get, BasePath, w.Organizer.Token))
            {
                Assert.True((await JsonAsync(list)).GetProperty("items")[0].GetProperty("blockedByMe").GetBoolean());
            }

            using (var unblock = await UnblockAsync(client, w.Organizer, id))
            {
                Assert.Equal(HttpStatusCode.NoContent, unblock.StatusCode);
            }

            await SendAsync(client, w.Participant, id, "voltei");
            await SendAsync(client, w.Organizer, id, "ok");
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Mutual_block_tells_the_sender_only_what_they_did_and_a_stranger_gets_404_on_block_and_report()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);
            Assert.Equal(HttpStatusCode.NoContent, (await BlockAsync(client, w.Organizer, id)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await BlockAsync(client, w.Participant, id)).StatusCode);

            using var response = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "x" });
            Assert.Equal(BlockedByMe, await ProblemTypeAsync(response));

            foreach (var send in new Func<Task<HttpResponseMessage>>[]
            {
                () => BlockAsync(client, w.Stranger, id),
                () => UnblockAsync(client, w.Stranger, id),
                () => CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Stranger.Token, new { reason = "x" }),
                () => BlockAsync(client, w.Stranger, Guid.NewGuid()),
            })
            {
                using var denied = await send();
                Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
                Assert.Equal(ConversationNotFound, await ProblemTypeAsync(denied));
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(0, await db.Set<UserBlock>().CountAsync(b => b.BlockerId == w.Stranger.Id));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Block_racing_with_sends_leaves_no_message_from_the_blocked_after_the_block_returns()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);

            var sends = Enumerable.Range(0, 12)
                .Select(i => CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = $"r{i}" }))
                .ToList();
            var block = await BlockAsync(client, w.Organizer, id);
            Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);

            async Task<int> CountAsync()
            {
                using var scope = factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                return await db.Set<ConversationMessage>().CountAsync(m => m.ConversationId == id && m.AuthorId == w.Participant.Id);
            }

            var atBlock = await CountAsync();
            var responses = await Task.WhenAll(sends);
            foreach (var response in responses)
            {
                Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict);
                response.Dispose();
            }

            Assert.Equal(atBlock, await CountAsync());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Report_stores_evidence_without_names_or_ids_and_is_idempotent_for_24_hours()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);

            using var first = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Participant.Token, new { reason = "  Ofensivo  " });
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            var raw = await first.Content.ReadAsStringAsync();
            Assert.Equal("""{"received":true}""", raw);

            using var again = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Participant.Token, new { reason = "de novo" });
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var report = await db.Set<UserReport>().AsNoTracking().SingleAsync(r => r.ConversationId == id);
            Assert.Equal(w.Participant.Id, report.ReporterId);
            Assert.Equal(w.Organizer.Id, report.ReportedUserId);
            Assert.Equal("Ofensivo", report.Reason);
            Assert.DoesNotContain(w.Participant.Id.ToString(), report.EvidenceJson);
            Assert.DoesNotContain(w.Organizer.Id.ToString(), report.EvidenceJson);
            var evidence = JsonDocument.Parse(report.EvidenceJson).RootElement.EnumerateArray().ToList();
            Assert.Equal(["reporter", "reported"], evidence.Select(e => e.GetProperty("author").GetString()!).ToArray());
            Assert.Equal(["primeira", "resposta"], evidence.Select(e => e.GetProperty("text").GetString()!).ToArray());

            // Passadas 24 h, uma nova denúncia grava nova evidência.
            await db.Set<UserReport>().Where(r => r.ConversationId == id)
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.CreatedAt, DateTimeOffset.UtcNow.AddHours(-25)));
            using var later = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Participant.Token, new { });
            Assert.Equal(HttpStatusCode.Created, later.StatusCode);
            Assert.Equal(2, await db.Set<UserReport>().CountAsync(r => r.ConversationId == id));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Report_keeps_at_most_20_messages_and_rejects_a_reason_over_500()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (w, id) = await ConversationAsync(factory, client, emails);
            for (var i = 0; i < 25; i++)
            {
                await SendAsync(client, w.Participant, id, $"spam{i}");
            }

            using var tooLong = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Participant.Token, new { reason = new string('r', 501) });
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
            Assert.Equal("https://fecha11.app/errors/invalid-report", await ProblemTypeAsync(tooLong));

            using var ok = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Organizer.Token, new { reason = new string('r', 500) });
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var report = await db.Set<UserReport>().AsNoTracking().SingleAsync(r => r.ConversationId == id);
            var evidence = JsonDocument.Parse(report.EvidenceJson).RootElement.EnumerateArray().ToList();
            Assert.Equal(20, evidence.Count);
            Assert.Equal("spam24", evidence[^1].GetProperty("text").GetString());
            Assert.All(evidence.Take(20), e => Assert.Equal("reported", e.GetProperty("author").GetString()));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Block_and_report_are_rate_limited()
    {
        await using var factory = new MessagesTestFactory(actions: "4");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            Assert.Equal(HttpStatusCode.NoContent, (await BlockAsync(client, w.Participant, id)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await UnblockAsync(client, w.Participant, id)).StatusCode);
            using var report = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/report", w.Participant.Token, new { });
            Assert.Equal(HttpStatusCode.Created, report.StatusCode);
            using var blocked = await BlockAsync(client, w.Participant, id);
            Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }
}
