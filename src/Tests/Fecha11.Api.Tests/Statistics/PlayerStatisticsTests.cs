using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Statistics;

/// <summary>Fábrica de teste das estatísticas (spec 0022): Development, sem servidor Hangfire, limite de taxa configurável.</summary>
internal sealed class StatisticsTestFactory(string? permitLimit = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        if (permitLimit is not null)
        {
            builder.UseSetting("RateLimiting:PlayerStatistics:PermitLimit", permitLimit);
        }
    }
}

/// <summary>
/// <c>GET /api/v1/users/{id}/statistics</c> (spec 0022, ADR 0026): jogos por categoria/nível, organizadas, sequência
/// por série, exclusões (cancelada, não confirmada, não encerrada) e privacidade da resposta.
/// </summary>
public sealed class PlayerStatisticsTests
{
    private const string Prefix = "stats";

    private static string Path(Guid userId) => $"/api/v1/users/{userId}/statistics";

    private static DateTimeOffset Past(int daysAgo) => DateTimeOffset.UtcNow.AddDays(-daysAgo).AddHours(-5);

    private static async Task<(Guid Id, string Token)> UserAsync(StatisticsTestFactory factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"{Prefix}-{name}");
        emails.Add(email);
        return await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, Guid userId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Path(userId));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> StatsAsync(HttpClient client, Guid userId, string token)
    {
        using var response = await GetAsync(client, userId, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Insere mais uma ocorrência na mesma partida (série).</summary>
    private static async Task<Guid> AddOccurrenceAsync(
        StatisticsTestFactory factory,
        Guid matchId,
        DateTimeOffset startsAt,
        MatchOccurrenceStatus status = MatchOccurrenceStatus.Active)
    {
        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = matchId,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 10,
            MinimumPlayers = 1,
            ConfirmedCount = 0,
            Status = status,
        };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();
        return occurrence.Id;
    }

    private static Task ReserveAsync(StatisticsTestFactory factory, Guid occurrenceId, Guid userId, MatchReservationStatus status) =>
        ReservationTestSupport.AddReservationAsync(factory, occurrenceId, userId, status);

    private static async Task SetMatchAsync(StatisticsTestFactory factory, Guid matchId, string? category = null, string? level = null, MatchStatus? status = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var match = await db.Set<Match>().SingleAsync(m => m.Id == matchId);
        match.SportCategoryId = category ?? match.SportCategoryId;
        match.CompetitionLevelId = level ?? match.CompetitionLevelId;
        match.Status = status ?? match.Status;
        await db.SaveChangesAsync();
    }

    private static async Task CleanAsync(StatisticsTestFactory factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    private static List<(string Id, int Count)> Counts(JsonElement list) =>
        list.EnumerateArray().Select(i => (i.GetProperty("id").GetString()!, i.GetProperty("count").GetInt32())).ToList();

    [Fact]
    public async Task User_without_history_gets_zeros_and_empty_lists()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (id, token) = await UserAsync(factory, client, emails, "empty");

            using var response = await GetAsync(client, id, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(0, body.GetProperty("totalPlayed").GetInt32());
            Assert.Empty(body.GetProperty("byCategory").EnumerateArray());
            Assert.Empty(body.GetProperty("byLevel").EnumerateArray());
            Assert.Equal(0, body.GetProperty("organized").GetInt32());
            Assert.Equal(0, body.GetProperty("longestStreak").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Totals_by_category_level_organized_and_streak_match_a_known_history()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "org");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "pl");

            // Série A (Futsal/Recreativo, organizada por org): 3 datas passadas seguidas; jogador em todas.
            var a1 = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(30));
            var a2 = await AddOccurrenceAsync(factory, a1.MatchId, Past(23));
            var a3 = await AddOccurrenceAsync(factory, a1.MatchId, Past(16));
            foreach (var occurrence in new[] { a1.OccurrenceId, a2, a3 })
            {
                await ReserveAsync(factory, occurrence, playerId, MatchReservationStatus.Confirmed);
            }

            // Partida única B (Society/Campeonato), jogador confirmado.
            var b = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(5));
            await SetMatchAsync(factory, b.MatchId, "Society", "Campeonato");
            await ReserveAsync(factory, b.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var player = await StatsAsync(client, playerId, playerToken);
            Assert.Equal(4, player.GetProperty("totalPlayed").GetInt32());
            Assert.Equal([("Futsal", 3), ("Society", 1)], Counts(player.GetProperty("byCategory")));
            Assert.Equal([("Recreativo", 3), ("Campeonato", 1)], Counts(player.GetProperty("byLevel")));
            Assert.Equal(0, player.GetProperty("organized").GetInt32());
            Assert.Equal(3, player.GetProperty("longestStreak").GetInt32());

            // Organizador: 4 jogos (a própria reserva Confirmed só existe na primeira ocorrência de cada partida) e 2 partidas.
            var organizer = await StatsAsync(client, orgId, orgToken);
            Assert.Equal(2, organizer.GetProperty("totalPlayed").GetInt32());
            Assert.Equal(2, organizer.GetProperty("organized").GetInt32());
            Assert.Equal(1, organizer.GetProperty("longestStreak").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Streak_breaks_on_a_missed_date_and_ignores_a_cancelled_one()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "sorg");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "spl");
            var (otherId, otherToken) = await UserAsync(factory, client, emails, "sot");

            // Série de 7 datas: jogador vai nas 1, 2, [3 cancelada], 4, falta na 5 (Pending), vai na 6 e 7.
            var s1 = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(70));
            var s2 = await AddOccurrenceAsync(factory, s1.MatchId, Past(63));
            var s3 = await AddOccurrenceAsync(factory, s1.MatchId, Past(56), MatchOccurrenceStatus.Cancelled);
            var s4 = await AddOccurrenceAsync(factory, s1.MatchId, Past(49));
            var s5 = await AddOccurrenceAsync(factory, s1.MatchId, Past(42));
            var s6 = await AddOccurrenceAsync(factory, s1.MatchId, Past(35));
            var s7 = await AddOccurrenceAsync(factory, s1.MatchId, Past(28));
            foreach (var occurrence in new[] { s1.OccurrenceId, s2, s3, s4, s6, s7 })
            {
                await ReserveAsync(factory, occurrence, playerId, MatchReservationStatus.Confirmed);
            }

            await ReserveAsync(factory, s5, playerId, MatchReservationStatus.Pending);

            // Outro usuário falta na data 4 (Rejected): a corrida dele é 1, 2 e depois 5 e 6 → máx 3 (5, 6, 7).
            foreach (var occurrence in new[] { s1.OccurrenceId, s2, s5, s6, s7 })
            {
                await ReserveAsync(factory, occurrence, otherId, MatchReservationStatus.Confirmed);
            }

            await ReserveAsync(factory, s4, otherId, MatchReservationStatus.Rejected);

            var player = await StatsAsync(client, playerId, playerToken);
            Assert.Equal(5, player.GetProperty("totalPlayed").GetInt32());
            // 1, 2, 4 seguidas (a data 3 cancelada é ignorada) = 3; depois a 5 quebra; 6 e 7 = 2.
            Assert.Equal(3, player.GetProperty("longestStreak").GetInt32());

            var other = await StatsAsync(client, otherId, otherToken);
            Assert.Equal(3, other.GetProperty("longestStreak").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(MatchReservationStatus.Pending)]
    [InlineData(MatchReservationStatus.Waitlisted)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Rejected)]
    [InlineData(MatchReservationStatus.Removed)]
    public async Task Reservation_that_is_not_confirmed_never_counts(MatchReservationStatus status)
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, $"nc{status}o");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, $"nc{status}p");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(3));
            await ReserveAsync(factory, fixture.OccurrenceId, playerId, status);

            var stats = await StatsAsync(client, playerId, playerToken);
            Assert.Equal(0, stats.GetProperty("totalPlayed").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Future_occurrence_and_one_ending_after_now_do_not_count()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "fo");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "fp");
            var future = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10);
            // Começou há 1 h e termina daqui a 1 h: em andamento, ainda não encerrada.
            var running = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: DateTimeOffset.UtcNow.AddHours(-1));
            await ReserveAsync(factory, future.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await ReserveAsync(factory, running.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            Assert.Equal(0, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());
            var organizer = await StatsAsync(client, orgId, orgToken);
            Assert.Equal(0, organizer.GetProperty("organized").GetInt32());
            Assert.Equal(0, organizer.GetProperty("totalPlayed").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Past_cancelled_occurrence_or_match_never_counts_as_played_or_organized()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "co");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "cp");
            var cancelledOccurrence = await ReservationTestSupport.InsertOccurrenceAsync(
                factory, orgId, 10, occurrenceStatus: MatchOccurrenceStatus.Cancelled, startsAt: Past(4));
            var cancelledMatch = await ReservationTestSupport.InsertOccurrenceAsync(
                factory, orgId, 10, matchStatus: MatchStatus.Cancelled, startsAt: Past(4));
            await ReserveAsync(factory, cancelledOccurrence.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await ReserveAsync(factory, cancelledMatch.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            var player = await StatsAsync(client, playerId, playerToken);
            Assert.Equal(0, player.GetProperty("totalPlayed").GetInt32());
            var organizer = await StatsAsync(client, orgId, orgToken);
            Assert.Equal(0, organizer.GetProperty("organized").GetInt32());
            Assert.Equal(0, organizer.GetProperty("totalPlayed").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Occurrence_cancelled_after_it_was_played_drops_out_of_the_total()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "ro");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "rp");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(6));
            await ReserveAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            Assert.Equal(1, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchOccurrence>().Where(o => o.Id == fixture.OccurrenceId)
                    .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, MatchOccurrenceStatus.Cancelled));
            }

            Assert.Equal(0, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Organizer_who_cancelled_his_own_reservation_still_organized_but_did_not_play()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "oc");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(2));
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<MatchReservation>()
                    .Where(r => r.OccurrenceId == fixture.OccurrenceId && r.UserId == orgId)
                    .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, MatchReservationStatus.Cancelled));
            }

            var organizer = await StatsAsync(client, orgId, orgToken);
            Assert.Equal(1, organizer.GetProperty("organized").GetInt32());
            Assert.Equal(0, organizer.GetProperty("totalPlayed").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Past_dates_of_a_series_still_count_after_the_future_ones_are_cancelled()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "so");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "sp");
            var first = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(9));
            var future = await AddOccurrenceAsync(factory, first.MatchId, DateTimeOffset.UtcNow.AddDays(5), MatchOccurrenceStatus.Cancelled);
            await ReserveAsync(factory, first.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await ReserveAsync(factory, future, playerId, MatchReservationStatus.Confirmed);

            Assert.Equal(1, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());
            Assert.Equal(1, (await StatsAsync(client, orgId, orgToken)).GetProperty("organized").GetInt32());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Another_user_sees_only_aggregates_without_ids_or_names()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "po");
            var (playerId, _) = await UserAsync(factory, client, emails, "pp");
            var (_, viewerToken) = await UserAsync(factory, client, emails, "pv");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: Past(2));
            await ReserveAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            using var response = await GetAsync(client, playerId, viewerToken);
            var raw = await response.Content.ReadAsStringAsync();
            var body = JsonDocument.Parse(raw).RootElement;
            Assert.Equal(1, body.GetProperty("totalPlayed").GetInt32());
            Assert.Equal(
                ["byCategory", "byLevel", "longestStreak", "organized", "totalPlayed"],
                body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
            foreach (var secret in new[] { fixture.MatchId.ToString(), fixture.OccurrenceId.ToString(), orgId.ToString(), playerId.ToString(), "Fixture solicitação" })
            {
                Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unknown_user_is_404_and_anonymous_is_401_and_unverified_is_403()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        var unverified = UniqueEmail($"{Prefix}-unv");
        emails.Add(unverified);
        try
        {
            var (id, token) = await UserAsync(factory, client, emails, "auth");

            using var unknown = await GetAsync(client, Guid.NewGuid(), token);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

            using var anonymous = await GetAsync(client, id, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverified);
            using var forbidden = await GetAsync(client, id, MatchCreationTests.SignAccessToken(unverifiedId, DefaultTestJwtSigningKey));
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Requests_are_rate_limited_per_user()
    {
        await using var factory = new StatisticsTestFactory("2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (id, token) = await UserAsync(factory, client, emails, "rl");
            var codes = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await GetAsync(client, id, token);
                codes.Add(response.StatusCode);
            }

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], codes);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Dev_move_to_past_makes_a_future_confirmed_occurrence_count_and_does_not_exist_in_production()
    {
        await using var factory = new StatisticsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "dvo");
            var (playerId, playerToken) = await UserAsync(factory, client, emails, "dvp");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10);
            await ReserveAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            Assert.Equal(0, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());

            using (var move = await client.PostAsync($"/api/v1/dev/occurrences/{fixture.OccurrenceId}/move-to-past", null))
            {
                Assert.Equal(HttpStatusCode.NoContent, move.StatusCode);
            }

            Assert.Equal(1, (await StatsAsync(client, playerId, playerToken)).GetProperty("totalPlayed").GetInt32());

            using var unknown = await client.PostAsync($"/api/v1/dev/occurrences/{Guid.NewGuid()}/move-to-past", null);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }

        await using var production = new Fecha11.Api.Tests.Identity.VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var prodClient = production.CreateClient();
        using var prodMove = await prodClient.PostAsync($"/api/v1/dev/occurrences/{Guid.NewGuid()}/move-to-past", null);
        Assert.Equal(HttpStatusCode.NotFound, prodMove.StatusCode);
    }
}
