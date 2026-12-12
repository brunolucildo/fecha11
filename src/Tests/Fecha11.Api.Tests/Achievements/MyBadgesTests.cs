using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Statistics;
using Fecha11.Modules.Achievements.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Achievements;

/// <summary>Fábrica de teste dos emblemas (spec 0023): Development, sem Hangfire, limite de taxa configurável.</summary>
internal sealed class BadgesTestFactory(string? permitLimit = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        if (permitLimit is not null)
        {
            builder.UseSetting("RateLimiting:Badges:PermitLimit", permitLimit);
        }
    }
}

/// <summary>
/// <c>GET /api/v1/me/badges</c> (spec 0023, ADR 0027): catálogo de 8 emblemas, concessão ao abrir (idempotente,
/// inclusive em paralelo), limiares exatos, permanência e privacidade da resposta.
/// </summary>
public sealed class MyBadgesTests
{
    private const string Prefix = "badges";
    private const string Path = "/api/v1/me/badges";

    private static readonly string[] CatalogOrder =
        ["FirstMatch", "FiveMatches", "TenMatches", "TwentyFiveMatches", "FirstOrganized", "FiveOrganized", "Streak3", "Streak10"];

    private static DateTimeOffset Past(int daysAgo) => DateTimeOffset.UtcNow.AddDays(-daysAgo).AddHours(-5);

    private static async Task<(Guid Id, string Token)> UserAsync(BadgesTestFactory factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"{Prefix}-{name}");
        emails.Add(email);
        return await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }

    private static async Task<List<string>> UnlockedAsync(HttpClient client, string token)
    {
        using var response = await GetAsync(client, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("items").EnumerateArray()
            .Where(item => item.GetProperty("unlocked").GetBoolean())
            .Select(item => item.GetProperty("id").GetString()!)
            .ToList();
    }

    /// <summary>Cria uma partida passada do organizador, com o jogador confirmado, e devolve a ocorrência.</summary>
    private static async Task<ReservationTestSupport.Fixture> PlayedMatchAsync(BadgesTestFactory factory, Guid organizerId, Guid playerId, int daysAgo)
    {
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, 10, startsAt: Past(daysAgo));
        await ReservationTestSupport.AddReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
        return fixture;
    }

    private static async Task<Guid> AddOccurrenceAsync(BadgesTestFactory factory, Guid matchId, DateTimeOffset startsAt, Guid playerId)
    {
        var occurrence = new Fecha11.Modules.Matches.Domain.MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = matchId,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 10,
            MinimumPlayers = 1,
            ConfirmedCount = 0,
            Status = Fecha11.Modules.Matches.Domain.MatchOccurrenceStatus.Active,
        };
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            db.Set<Fecha11.Modules.Matches.Domain.MatchOccurrence>().Add(occurrence);
            await db.SaveChangesAsync();
        }

        await ReservationTestSupport.AddReservationAsync(factory, occurrence.Id, playerId, MatchReservationStatus.Confirmed);
        return occurrence.Id;
    }

    private static async Task CleanAsync(BadgesTestFactory factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task New_user_gets_the_whole_catalog_locked_in_order_with_no_store()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (_, token) = await UserAsync(factory, client, emails, "empty");

            using var response = await GetAsync(client, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var items = body.GetProperty("items").EnumerateArray().ToList();

            Assert.Equal(CatalogOrder, items.Select(i => i.GetProperty("id").GetString()).ToArray());
            Assert.All(items, item =>
            {
                Assert.False(item.GetProperty("unlocked").GetBoolean());
                Assert.Equal(JsonValueKind.Null, item.GetProperty("unlockedAt").ValueKind);
                Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("name").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("description").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(item.GetProperty("icon").GetString()));
                // Só o próprio catálogo e o estado: nenhum id de terceiro, partida ou usuário.
                Assert.Equal(
                    ["description", "icon", "id", "name", "unlocked", "unlockedAt"],
                    item.EnumerateObject().Select(p => p.Name).Order().ToArray());
            });
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Played_badges_unlock_exactly_at_1_5_10_and_25_games()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (playerId, token) = await UserAsync(factory, client, emails, "pl");

            var played = 0;
            async Task PlayUntilAsync(int total)
            {
                while (played < total)
                {
                    await PlayedMatchAsync(factory, orgId, playerId, 100 - played);
                    played++;
                }
            }

            Assert.Empty(await UnlockedAsync(client, token));

            await PlayUntilAsync(1);
            Assert.Equal(["FirstMatch"], await UnlockedAsync(client, token));

            await PlayUntilAsync(4);
            Assert.Equal(["FirstMatch"], await UnlockedAsync(client, token));
            await PlayUntilAsync(5);
            Assert.Equal(["FirstMatch", "FiveMatches"], await UnlockedAsync(client, token));

            await PlayUntilAsync(9);
            Assert.Equal(["FirstMatch", "FiveMatches"], await UnlockedAsync(client, token));
            await PlayUntilAsync(10);
            Assert.Equal(["FirstMatch", "FiveMatches", "TenMatches"], await UnlockedAsync(client, token));

            await PlayUntilAsync(24);
            Assert.Equal(["FirstMatch", "FiveMatches", "TenMatches"], await UnlockedAsync(client, token));
            await PlayUntilAsync(25);
            Assert.Equal(["FirstMatch", "FiveMatches", "TenMatches", "TwentyFiveMatches"], await UnlockedAsync(client, token));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Organized_badges_unlock_exactly_at_1_and_5_matches()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, token) = await UserAsync(factory, client, emails, "org");

            // O organizador também joga a própria partida (reserva Confirmed do fixture): FirstMatch vem junto.
            await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(50));
            Assert.Equal(["FirstMatch", "FirstOrganized"], await UnlockedAsync(client, token));

            for (var i = 1; i < 4; i++)
            {
                await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(50 - i));
            }

            var fourOrganized = await UnlockedAsync(client, token);
            Assert.Contains("FirstOrganized", fourOrganized);
            Assert.DoesNotContain("FiveOrganized", fourOrganized);

            await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(40));
            Assert.Contains("FiveOrganized", await UnlockedAsync(client, token));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Streak_badges_unlock_at_3_and_10_consecutive_games_of_the_same_series()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (playerId, token) = await UserAsync(factory, client, emails, "pl");

            var first = await PlayedMatchAsync(factory, orgId, playerId, 100);
            await AddOccurrenceAsync(factory, first.MatchId, Past(93), playerId);
            Assert.DoesNotContain("Streak3", await UnlockedAsync(client, token));

            await AddOccurrenceAsync(factory, first.MatchId, Past(86), playerId);
            var three = await UnlockedAsync(client, token);
            Assert.Contains("Streak3", three);
            Assert.DoesNotContain("Streak10", three);

            for (var i = 3; i < 9; i++)
            {
                await AddOccurrenceAsync(factory, first.MatchId, Past(100 - 7 * i), playerId);
            }

            Assert.DoesNotContain("Streak10", await UnlockedAsync(client, token));

            await AddOccurrenceAsync(factory, first.MatchId, Past(100 - 7 * 9), playerId);
            Assert.Contains("Streak10", await UnlockedAsync(client, token));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unlocked_badge_is_permanent_and_keeps_its_date_after_a_retroactive_cancellation()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (playerId, token) = await UserAsync(factory, client, emails, "pl");
            var fixture = await PlayedMatchAsync(factory, orgId, playerId, 10);

            using var firstResponse = await GetAsync(client, token);
            var firstBody = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
            var firstAt = firstBody.GetProperty("items")[0].GetProperty("unlockedAt").GetDateTimeOffset();
            Assert.True(firstBody.GetProperty("items")[0].GetProperty("unlocked").GetBoolean());

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                var reservation = await db.Set<MatchReservation>()
                    .SingleAsync(r => r.OccurrenceId == fixture.OccurrenceId && r.UserId == playerId);
                reservation.Status = MatchReservationStatus.Cancelled;
                await db.SaveChangesAsync();
            }

            using var secondResponse = await GetAsync(client, token);
            var secondBody = await secondResponse.Content.ReadFromJsonAsync<JsonElement>();
            var item = secondBody.GetProperty("items")[0];
            Assert.True(item.GetProperty("unlocked").GetBoolean());
            Assert.Equal(firstAt, item.GetProperty("unlockedAt").GetDateTimeOffset());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Repeated_and_parallel_calls_never_duplicate_a_badge()
    {
        await using var factory = new BadgesTestFactory("100");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (playerId, token) = await UserAsync(factory, client, emails, "pl");
            for (var i = 0; i < 5; i++)
            {
                await PlayedMatchAsync(factory, orgId, playerId, 60 - i);
            }

            Assert.Equal(["FirstMatch", "FiveMatches"], await UnlockedAsync(client, token));
            Assert.Equal(["FirstMatch", "FiveMatches"], await UnlockedAsync(client, token));
            Assert.Equal(2, await CountRowsAsync(factory, playerId));

            // Novo jogador, mesmo histórico, 8 chamadas simultâneas.
            var (parallelId, parallelToken) = await UserAsync(factory, client, emails, "par");
            for (var i = 0; i < 5; i++)
            {
                await PlayedMatchAsync(factory, orgId, parallelId, 30 - i);
            }

            var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => UnlockedAsync(client, parallelToken)));
            Assert.All(results, unlocked => Assert.Equal(["FirstMatch", "FiveMatches"], unlocked));
            Assert.Equal(2, await CountRowsAsync(factory, parallelId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    private static async Task<int> CountRowsAsync(BadgesTestFactory factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<UserBadge>().CountAsync(badge => badge.UserId == userId);
    }

    [Fact]
    public async Task Each_user_only_sees_and_receives_their_own_badges()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "pl");
            var (_, otherToken) = await UserAsync(factory, client, emails, "other");
            await PlayedMatchAsync(factory, orgId, playerId, 10);

            Assert.Equal(["FirstMatch"], await UnlockedAsync(client, playerToken));
            Assert.Empty(await UnlockedAsync(client, otherToken));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Anonymous_gets_401_and_unverified_user_gets_403()
    {
        await using var factory = new BadgesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        var unverified = UniqueEmail($"{Prefix}-unv");
        emails.Add(unverified);
        try
        {
            using var anonymous = await GetAsync(client, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverified);
            using var forbidden = await GetAsync(client, MatchCreationTests.SignAccessToken(unverifiedId, DefaultTestJwtSigningKey));
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Rate_limit_returns_429_after_the_configured_permit_limit()
    {
        await using var factory = new BadgesTestFactory("2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (_, token) = await UserAsync(factory, client, emails, "rl");
            var codes = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await GetAsync(client, token);
                codes.Add(response.StatusCode);
            }

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], codes);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}
