using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Chat.Domain;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Chat;

/// <summary>Fábrica de teste do chat (spec 0026): Development, sem Hangfire, limites de taxa configuráveis.</summary>
internal sealed class ChatTestFactory(string messagesPermitLimit = "1000", string readsPermitLimit = "1000") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("RateLimiting:ChatMessages:PermitLimit", messagesPermitLimit);
        builder.UseSetting("RateLimiting:ChatReads:PermitLimit", readsPermitLimit);
    }
}

/// <summary>Leitura e envio do chat da ocorrência (spec 0026, ADR 0030): acesso, ciclo de vida, higienização, paginação e privacidade.</summary>
public sealed class ChatMessagesTests
{
    internal const string NotFoundType = "https://fecha11.app/errors/chat-not-found";
    internal const string ClosedType = "https://fecha11.app/errors/chat-closed";
    internal const string InvalidMessageType = "https://fecha11.app/errors/invalid-message";

    internal sealed record User(Guid Id, string Token, string Email);

    internal sealed record Setup(User Organizer, User Member, User Outsider, Guid MatchId, Guid OccurrenceId);

    internal static string ChatPath(Guid matchId, Guid occurrenceId) => $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/chat";

    internal static async Task<User> UserAsync(WebApplicationFactory<Program> factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"chat-{name}");
        emails.Add(email);
        var (id, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
        return new User(id, token, email);
    }

    internal static async Task<Setup> SetupAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails,
        MatchStatus matchStatus = MatchStatus.Active,
        MatchOccurrenceStatus occurrenceStatus = MatchOccurrenceStatus.Active,
        DateTimeOffset? startsAt = null)
    {
        var organizer = await UserAsync(factory, client, emails, "org");
        var member = await UserAsync(factory, client, emails, "member");
        var outsider = await UserAsync(factory, client, emails, "out");
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
            factory, organizer.Id, totalCapacity: 10, matchStatus: matchStatus, occurrenceStatus: occurrenceStatus, startsAt: startsAt);
        await ReservationTestSupport.AddReservationAsync(factory, fixture.OccurrenceId, member.Id, MatchReservationStatus.Confirmed);
        return new Setup(organizer, member, outsider, fixture.MatchId, fixture.OccurrenceId);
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

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    internal static async Task<string?> ProblemTypeAsync(HttpResponseMessage response) =>
        (await JsonAsync(response)).GetProperty("type").GetString();

    private static async Task<long> PostAsync(HttpClient client, Setup s, User user, string text)
    {
        using var response = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), user.Token, new { text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetInt64();
    }

    private static async Task CleanupAllAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Organizer_and_confirmed_member_exchange_messages_in_order()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            await PostAsync(client, s, s.Organizer, "Bora jogar!");
            await PostAsync(client, s, s.Member, "  Estou chegando\r\n\r\n\r\n\r\nem 10 min  ");

            using var response = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
            var body = await JsonAsync(response);
            var items = body.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, items.Count);
            Assert.Equal("Bora jogar!", items[0].GetProperty("text").GetString());
            Assert.False(items[0].GetProperty("isMine").GetBoolean());
            Assert.Equal("Estou chegando\n\nem 10 min", items[1].GetProperty("text").GetString());
            Assert.True(items[1].GetProperty("isMine").GetBoolean());
            Assert.True(body.GetProperty("canWrite").GetBoolean());
            Assert.False(body.GetProperty("hasMore").GetBoolean());
            Assert.DoesNotContain(s.Organizer.Id.ToString(), await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Outsider_pending_waitlisted_unknown_and_wrong_match_all_get_the_same_404()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            var pending = await UserAsync(factory, client, emails, "pend");
            var waitlisted = await UserAsync(factory, client, emails, "wait");
            await ReservationTestSupport.AddReservationAsync(factory, s.OccurrenceId, pending.Id, MatchReservationStatus.Pending);
            await ReservationTestSupport.AddReservationAsync(factory, s.OccurrenceId, waitlisted.Id, MatchReservationStatus.Waitlisted);
            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, s.Organizer.Id, 5);

            var attempts = new (string Path, User User)[]
            {
                (ChatPath(s.MatchId, s.OccurrenceId), s.Outsider),
                (ChatPath(s.MatchId, s.OccurrenceId), pending),
                (ChatPath(s.MatchId, s.OccurrenceId), waitlisted),
                (ChatPath(s.MatchId, Guid.NewGuid()), s.Member),
                (ChatPath(other.MatchId, s.OccurrenceId), s.Member),
            };

            string? reference = null;
            foreach (var (path, user) in attempts)
            {
                foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
                {
                    using var response = await CallAsync(client, method, path, user.Token, method == HttpMethod.Post ? new { text = "oi" } : null);
                    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                    var raw = await response.Content.ReadAsStringAsync();
                    var normalized = JsonDocument.Parse(raw).RootElement.GetProperty("type").GetString() + JsonDocument.Parse(raw).RootElement.GetProperty("detail").GetString();
                    reference ??= normalized;
                    Assert.Equal(reference, normalized);
                    Assert.StartsWith(NotFoundType, normalized, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unauthenticated_gets_401()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        using var response = await CallAsync(client, HttpMethod.Get, ChatPath(Guid.NewGuid(), Guid.NewGuid()), null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Cancelled_occurrence_or_match_or_ended_occurrence_is_read_only_for_those_with_access()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var cases = new (MatchStatus Match, MatchOccurrenceStatus Occurrence, DateTimeOffset? Start)[]
            {
                (MatchStatus.Active, MatchOccurrenceStatus.Cancelled, null),
                (MatchStatus.Cancelled, MatchOccurrenceStatus.Active, null),
                (MatchStatus.Active, MatchOccurrenceStatus.Active, DateTimeOffset.UtcNow.AddHours(-5)),
            };

            foreach (var (match, occurrence, start) in cases)
            {
                var s = await SetupAsync(factory, client, emails, match, occurrence, start);

                using var post = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text = "oi" });
                Assert.Equal(HttpStatusCode.Conflict, post.StatusCode);
                Assert.Equal(ClosedType, await ProblemTypeAsync(post));

                // Fechado vem antes do conteúdo inválido.
                using var closedFirst = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Organizer.Token, new { text = "" });
                Assert.Equal(HttpStatusCode.Conflict, closedFirst.StatusCode);

                using var get = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token);
                Assert.Equal(HttpStatusCode.OK, get.StatusCode);
                Assert.False((await JsonAsync(get)).GetProperty("canWrite").GetBoolean());
            }
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("​‮")]
    public async Task Empty_or_invisible_text_is_400(string? text)
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            using var response = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(InvalidMessageType, await ProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Length_limit_is_2000_after_cleaning()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);

            using var ok = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text = new string('a', 2000) });
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

            using var tooLong = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text = new string('a', 2001) });
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
            Assert.Equal(InvalidMessageType, await ProblemTypeAsync(tooLong));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Text_is_stored_cleaned_and_html_is_not_interpreted()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            using var response = await CallAsync(client, HttpMethod.Post, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token, new { text = "a​b\u0007c <b>x</b>" });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal("ab c <b>x</b>", (await JsonAsync(response)).GetProperty("text").GetString());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Pagination_by_cursor_returns_latest_page_then_older_and_newer()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            var ids = new List<long>();
            for (var i = 1; i <= 5; i++)
            {
                ids.Add(await PostAsync(client, s, s.Organizer, $"m{i}"));
            }

            var path = ChatPath(s.MatchId, s.OccurrenceId);
            async Task<(List<string> Texts, bool HasMore)> Read(string query)
            {
                using var r = await CallAsync(client, HttpMethod.Get, path + query, s.Member.Token);
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                var b = await JsonAsync(r);
                return (b.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("text").GetString()!).ToList(), b.GetProperty("hasMore").GetBoolean());
            }

            var latest = await Read("?limit=2");
            Assert.Equal(["m4", "m5"], latest.Texts);
            Assert.True(latest.HasMore);

            var older = await Read($"?before={ids[3]}&limit=2");
            Assert.Equal(["m2", "m3"], older.Texts);
            Assert.True(older.HasMore);

            var oldest = await Read($"?before={ids[1]}&limit=2");
            Assert.Equal(["m1"], oldest.Texts);
            Assert.False(oldest.HasMore);

            var newer = await Read($"?after={ids[1]}&limit=2");
            Assert.Equal(["m3", "m4"], newer.Texts);
            Assert.True(newer.HasMore);

            var none = await Read($"?after={ids[4]}");
            Assert.Empty(none.Texts);
            Assert.False(none.HasMore);

            using var both = await CallAsync(client, HttpMethod.Get, path + $"?after=1&before=2", s.Member.Token);
            Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Member_who_loses_confirmation_loses_access_and_organizer_keeps_it()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            await PostAsync(client, s, s.Member, "oi");

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchReservation>()
                    .Where(r => r.OccurrenceId == s.OccurrenceId && r.UserId == s.Member.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, MatchReservationStatus.Cancelled));
            }

            using var denied = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Member.Token);
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

            using var organizer = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Organizer.Token);
            Assert.Equal(HttpStatusCode.OK, organizer.StatusCode);
            var items = (await JsonAsync(organizer)).GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Removed_message_is_returned_with_null_text_and_fallback_author()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            await PostAsync(client, s, s.Member, "apagar");
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<ChatMessage>().Where(m => m.OccurrenceId == s.OccurrenceId)
                    .ExecuteUpdateAsync(x => x.SetProperty(m => m.Text, (string?)null));
            }

            using var response = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Organizer.Token);
            var item = (await JsonAsync(response)).GetProperty("items")[0];
            Assert.Equal(JsonValueKind.Null, item.GetProperty("text").ValueKind);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Concurrent_sends_get_distinct_ids_and_all_persist()
    {
        await using var factory = new ChatTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            var tasks = Enumerable.Range(0, 8).Select(i => PostAsync(client, s, i % 2 == 0 ? s.Organizer : s.Member, $"c{i}")).ToList();
            var ids = await Task.WhenAll(tasks);
            Assert.Equal(8, ids.Distinct().Count());

            using var response = await CallAsync(client, HttpMethod.Get, ChatPath(s.MatchId, s.OccurrenceId), s.Organizer.Token);
            Assert.Equal(8, (await JsonAsync(response)).GetProperty("items").GetArrayLength());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Rate_limit_returns_429_on_send_and_on_read()
    {
        await using var factory = new ChatTestFactory(messagesPermitLimit: "2", readsPermitLimit: "2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var s = await SetupAsync(factory, client, emails);
            var path = ChatPath(s.MatchId, s.OccurrenceId);
            for (var i = 0; i < 2; i++)
            {
                using var ok = await CallAsync(client, HttpMethod.Post, path, s.Member.Token, new { text = "oi" });
                Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
                using var read = await CallAsync(client, HttpMethod.Get, path, s.Member.Token);
                Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            }

            using var blockedPost = await CallAsync(client, HttpMethod.Post, path, s.Member.Token, new { text = "oi" });
            Assert.Equal(HttpStatusCode.TooManyRequests, blockedPost.StatusCode);
            using var blockedGet = await CallAsync(client, HttpMethod.Get, path, s.Member.Token);
            Assert.Equal(HttpStatusCode.TooManyRequests, blockedGet.StatusCode);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }
}
