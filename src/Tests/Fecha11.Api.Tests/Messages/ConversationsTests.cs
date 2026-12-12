using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Groups;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Messages.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Messages;

/// <summary>Fábrica de teste das mensagens diretas (spec 0027): Development, sem Hangfire, limites configuráveis.</summary>
internal sealed class MessagesTestFactory(string messages = "1000", string reads = "1000", string actions = "1000") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("RateLimiting:DmMessages:PermitLimit", messages);
        builder.UseSetting("RateLimiting:DmReads:PermitLimit", reads);
        builder.UseSetting("RateLimiting:DmActions:PermitLimit", actions);
    }
}

/// <summary>Iniciar, listar, ler e enviar mensagem direta (spec 0027, ADR 0031): contexto compartilhado, isolamento, validação e privacidade.</summary>
public sealed class ConversationsTests
{
    internal const string BasePath = "/api/v1/conversations";
    internal const string TargetNotFound = "https://fecha11.app/errors/target-not-found";
    internal const string ConversationNotFound = "https://fecha11.app/errors/conversation-not-found";
    internal const string InvalidMessage = "https://fecha11.app/errors/invalid-message";

    internal sealed record User(Guid Id, string Token, string Email);

    internal sealed record World(User Organizer, User Participant, User Stranger, Guid MatchId, Guid OccurrenceId, Guid ReservationId);

    internal static async Task<User> UserAsync(WebApplicationFactory<Program> factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"dm-{name}");
        emails.Add(email);
        var (id, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
        return new User(id, token, email);
    }

    internal static async Task<World> WorldAsync(WebApplicationFactory<Program> factory, HttpClient client, List<string> emails)
    {
        var organizer = await UserAsync(factory, client, emails, "org");
        var participant = await UserAsync(factory, client, emails, "par");
        var stranger = await UserAsync(factory, client, emails, "out");
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizer.Id, totalCapacity: 10);
        await ReservationTestSupport.AddReservationAsync(factory, fixture.OccurrenceId, participant.Id, MatchReservationStatus.Confirmed);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var reservationId = await db.Set<MatchReservation>().AsNoTracking()
            .Where(r => r.OccurrenceId == fixture.OccurrenceId && r.UserId == participant.Id)
            .Select(r => r.Id).SingleAsync();
        return new World(organizer, participant, stranger, fixture.MatchId, fixture.OccurrenceId, reservationId);
    }

    internal static Task<HttpResponseMessage> CallAsync(HttpClient client, HttpMethod method, string path, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    internal static async Task<string?> ProblemTypeAsync(HttpResponseMessage response) =>
        (await JsonAsync(response)).GetProperty("type").GetString();

    internal static async Task<Guid> StartAsync(HttpClient client, User caller, object target)
    {
        using var response = await CallAsync(client, HttpMethod.Post, BasePath, caller.Token, target);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    internal static async Task<long> SendAsync(HttpClient client, User caller, Guid conversationId, string text)
    {
        using var response = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{conversationId}/messages", caller.Token, new { text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetInt64();
    }

    internal static async Task CleanupAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Participant_starts_a_conversation_with_the_match_organizer_and_it_is_idempotent_in_both_directions()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);

            var first = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var again = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var reverse = await StartAsync(client, w.Organizer, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = w.ReservationId });

            Assert.Equal(first, again);
            Assert.Equal(first, reverse);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(1, await db.Set<Conversation>().CountAsync(c => c.Id == first));
            Assert.Equal(2, await db.Set<ConversationReadState>().CountAsync(s => s.ConversationId == first));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Group_members_can_start_a_conversation_and_a_foreign_member_id_is_404()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var a = await UserAsync(factory, client, emails, "ga");
            var b = await UserAsync(factory, client, emails, "gb");
            var c = await UserAsync(factory, client, emails, "gc");
            var groupId = await GroupsManageTests.CreateGroupAsync(client, new GroupsManageTests.User(a.Id, a.Token, a.Email));
            var memberB = await GroupsManageTests.SeedMemberAsync(factory, groupId, b.Id, GroupMemberStatus.Member);
            var otherGroup = await GroupsManageTests.CreateGroupAsync(client, new GroupsManageTests.User(c.Id, c.Token, c.Email), "Outra turma");
            var memberOther = await GroupsManageTests.SeedMemberAsync(factory, otherGroup, b.Id, GroupMemberStatus.Member);

            var id = await StartAsync(client, a, new { kind = "GroupMember", groupId, memberId = memberB });
            Assert.NotEqual(Guid.Empty, id);

            // memberId de outro grupo, ou de um grupo de que o chamador não faz parte: mesmo 404.
            using var foreign = await CallAsync(client, HttpMethod.Post, BasePath, a.Token, new { kind = "GroupMember", groupId, memberId = memberOther });
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
            Assert.Equal(TargetNotFound, await ProblemTypeAsync(foreign));
            using var notMember = await CallAsync(client, HttpMethod.Post, BasePath, c.Token, new { kind = "GroupMember", groupId, memberId = memberB });
            Assert.Equal(HttpStatusCode.NotFound, notMember.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Invalid_unknown_or_unauthorized_targets_get_the_same_404_and_malformed_or_self_get_400()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, w.Organizer.Id, 5);

            var denied = new (User Caller, object Body)[]
            {
                (w.Participant, new { kind = "MatchOrganizer", matchId = Guid.NewGuid() }),
                (w.Participant, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = w.ReservationId }),
                (w.Organizer, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = Guid.NewGuid() }),
                (w.Organizer, new { kind = "MatchParticipant", matchId = other.MatchId, reservationId = w.ReservationId }),
                (w.Stranger, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = w.ReservationId }),
            };

            string? reference = null;
            foreach (var (caller, body) in denied)
            {
                using var response = await CallAsync(client, HttpMethod.Post, BasePath, caller.Token, body);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                var raw = await response.Content.ReadAsStringAsync();
                var doc = JsonDocument.Parse(raw).RootElement;
                var normalized = doc.GetProperty("type").GetString() + doc.GetProperty("detail").GetString();
                reference ??= normalized;
                Assert.Equal(reference, normalized);
                Assert.StartsWith(TargetNotFound, normalized, StringComparison.Ordinal);
            }

            foreach (var body in new object[] { new { kind = "Nope" }, new { kind = "MatchOrganizer" }, new { kind = "GroupMember", groupId = Guid.NewGuid() } })
            {
                using var response = await CallAsync(client, HttpMethod.Post, BasePath, w.Participant.Token, body);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                Assert.Equal("https://fecha11.app/errors/invalid-target", await ProblemTypeAsync(response));
            }

            using var self = await CallAsync(client, HttpMethod.Post, BasePath, w.Organizer.Token, new { kind = "MatchOrganizer", matchId = w.MatchId });
            Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
            Assert.Equal("https://fecha11.app/errors/cannot-message-self", await ProblemTypeAsync(self));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Two_users_exchange_messages_and_a_third_never_gets_in()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            await SendAsync(client, w.Participant, id, "Oi, organizador!");
            await SendAsync(client, w.Organizer, id, "  Oi!\r\n\r\n\r\n\r\nTem vaga.  ");

            using var read = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Organizer.Token);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Contains("no-store", read.Headers.CacheControl?.ToString());
            var raw = await read.Content.ReadAsStringAsync();
            var body = JsonDocument.Parse(raw).RootElement;
            var items = body.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, items.Count);
            Assert.False(items[0].GetProperty("isMine").GetBoolean());
            Assert.Equal("Oi, organizador!", items[0].GetProperty("text").GetString());
            Assert.True(items[1].GetProperty("isMine").GetBoolean());
            Assert.Equal("Oi!\n\nTem vaga.", items[1].GetProperty("text").GetString());
            Assert.True(body.GetProperty("canWrite").GetBoolean());
            Assert.False(body.GetProperty("blockedByMe").GetBoolean());
            Assert.DoesNotContain(w.Organizer.Id.ToString(), raw);
            Assert.DoesNotContain(w.Participant.Id.ToString(), raw);

            foreach (var (method, path, payload) in new (HttpMethod, string, object?)[]
            {
                (HttpMethod.Get, $"{BasePath}/{id}/messages", null),
                (HttpMethod.Post, $"{BasePath}/{id}/messages", new { text = "intruso" }),
                (HttpMethod.Get, $"{BasePath}/{Guid.NewGuid()}/messages", null),
            })
            {
                using var denied = await CallAsync(client, method, path, w.Stranger.Token, payload);
                Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
                Assert.Equal(ConversationNotFound, await ProblemTypeAsync(denied));
            }
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task List_shows_empty_conversation_only_to_who_started_it_and_orders_by_last_message()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, w.Organizer.Id, 5);
            var starter = await UserAsync(factory, client, emails, "st");
            await ReservationTestSupport.AddReservationAsync(factory, other.OccurrenceId, starter.Id, MatchReservationStatus.Confirmed);

            var empty = await StartAsync(client, starter, new { kind = "MatchOrganizer", matchId = other.MatchId });
            var talked = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            await SendAsync(client, w.Participant, talked, new string('x', 120));

            async Task<List<JsonElement>> ListAsync(User user)
            {
                using var response = await CallAsync(client, HttpMethod.Get, BasePath, user.Token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var raw = await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain(user.Id.ToString(), raw);
                return JsonDocument.Parse(raw).RootElement.GetProperty("items").EnumerateArray().Select(e => e.Clone()).ToList();
            }

            var starterList = await ListAsync(starter);
            Assert.Equal(empty, Assert.Single(starterList).GetProperty("id").GetGuid());

            var organizerList = await ListAsync(w.Organizer);
            var item = Assert.Single(organizerList);
            Assert.Equal(talked, item.GetProperty("id").GetGuid());
            Assert.Equal(80, item.GetProperty("preview").GetString()!.Length);
            Assert.Empty(await ListAsync(w.Stranger));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("​‮")]
    public async Task Empty_or_invisible_text_is_400(string? text)
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            using var response = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(InvalidMessage, await ProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Length_limit_is_2000_and_html_is_not_interpreted()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });

            using var ok = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = new string('a', 2000) });
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            using var tooLong = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = new string('a', 2001) });
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

            using var html = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "a​b\u0007c <b>x</b>" });
            Assert.Equal("ab c <b>x</b>", (await JsonAsync(html)).GetProperty("text").GetString());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Pagination_by_cursor_returns_latest_then_older_and_newer_and_rejects_both_cursors()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var id = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var ids = new List<long>();
            for (var i = 1; i <= 5; i++)
            {
                ids.Add(await SendAsync(client, w.Participant, id, $"m{i}"));
            }

            async Task<(List<string> Texts, bool HasMore)> Read(string query)
            {
                using var r = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages{query}", w.Organizer.Token);
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                var b = await JsonAsync(r);
                return (b.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("text").GetString()!).ToList(), b.GetProperty("hasMore").GetBoolean());
            }

            var latest = await Read("?limit=2");
            Assert.Equal(["m4", "m5"], latest.Texts);
            Assert.True(latest.HasMore);
            Assert.Equal(["m2", "m3"], (await Read($"?before={ids[3]}&limit=2")).Texts);
            Assert.Equal(["m1"], (await Read($"?before={ids[1]}&limit=2")).Texts);
            Assert.Equal(["m3", "m4"], (await Read($"?after={ids[1]}&limit=2")).Texts);
            Assert.Empty((await Read($"?after={ids[4]}")).Texts);

            using var both = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages?after=1&before=2", w.Organizer.Token);
            Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Concurrent_sends_get_distinct_ids_and_concurrent_starts_make_one_conversation()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);

            var starts = await Task.WhenAll(
                StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId }),
                StartAsync(client, w.Organizer, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = w.ReservationId }),
                StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId }),
                StartAsync(client, w.Organizer, new { kind = "MatchParticipant", matchId = w.MatchId, reservationId = w.ReservationId }));
            Assert.Single(starts.Distinct());

            var id = starts[0];
            var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => SendAsync(client, i % 2 == 0 ? w.Participant : w.Organizer, id, $"c{i}")));
            Assert.Equal(8, ids.Distinct().Count());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public void Pair_order_follows_the_postgres_uuid_order()
    {
        // Guids que diferem só no primeiro byte textual: o Guid.CompareTo do .NET não coincide com o uuid do Postgres.
        var small = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var big = Guid.Parse("01000000-0000-0000-0000-000000000000");
        var (low, high) = Fecha11.Modules.Messages.Application.DirectMessageUseCases.Order(big, small);
        Assert.Equal(small, low);
        Assert.Equal(big, high);
    }

    [Fact]
    public async Task Auth_and_rate_limits_apply()
    {
        await using var factory = new MessagesTestFactory(messages: "2", reads: "2", actions: "2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            using var anonymous = await CallAsync(client, HttpMethod.Get, BasePath, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var w = await WorldAsync(factory, client, emails);
            var target = new { kind = "MatchOrganizer", matchId = w.MatchId };
            var id = await StartAsync(client, w.Participant, target);
            await StartAsync(client, w.Participant, target);
            using var startBlocked = await CallAsync(client, HttpMethod.Post, BasePath, w.Participant.Token, target);
            Assert.Equal(HttpStatusCode.TooManyRequests, startBlocked.StatusCode);

            await SendAsync(client, w.Participant, id, "1");
            await SendAsync(client, w.Participant, id, "2");
            using var sendBlocked = await CallAsync(client, HttpMethod.Post, $"{BasePath}/{id}/messages", w.Participant.Token, new { text = "3" });
            Assert.Equal(HttpStatusCode.TooManyRequests, sendBlocked.StatusCode);

            for (var i = 0; i < 2; i++)
            {
                using var ok = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Participant.Token);
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using var readBlocked = await CallAsync(client, HttpMethod.Get, BasePath, w.Participant.Token);
            Assert.Equal(HttpStatusCode.TooManyRequests, readBlocked.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }
}
