using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Reviews.Application;
using Fecha11.Shared.Contracts.Reviews;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Reviews.ReviewsTestSupport;

namespace Fecha11.Api.Tests.Reviews;

/// <summary>Relógio ajustável dos testes de avaliação (fronteiras de término e de janela).</summary>
internal sealed class SettableClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// API de avaliação (spec 0021, fatia 2): regras R1–R3 e R5–R8, ordem fixa de erros,
/// upsert atômico, janela de 7 dias, validação/higienização, 401/403/404/429 e o
/// endpoint de dev que desloca a ocorrência para o passado.
/// </summary>
public sealed class ReviewsApiTests
{
    private const string Prefix = "rev-api";

    private static string Path(Guid matchId, Guid occurrenceId, string suffix = "") =>
        $"/api/v1/matches/{matchId}/occurrences/{occurrenceId}/reviews{suffix}";

    private sealed record Scenario(
        Guid OrganizerId,
        string OrganizerToken,
        Guid AuthorId,
        string AuthorToken,
        ReservationTestSupport.Fixture Fixture);

    /// <summary>Organizador + autor com reserva <c>Confirmed</c> numa ocorrência que terminou há 3 h.</summary>
    private static async Task<Scenario> SetupAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails,
        string name,
        MatchReservationStatus? authorReservation = MatchReservationStatus.Confirmed,
        bool past = true,
        MatchOccurrenceStatus occurrenceStatus = MatchOccurrenceStatus.Active,
        MatchStatus matchStatus = MatchStatus.Active)
    {
        var orgEmail = UniqueEmail($"{Prefix}-{name}-org");
        var authorEmail = UniqueEmail($"{Prefix}-{name}-aut");
        emails.Add(orgEmail);
        emails.Add(authorEmail);
        var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (authorId, authorToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, authorEmail);
        var startsAt = past ? DateTimeOffset.UtcNow.AddHours(-5) : DateTimeOffset.UtcNow.AddDays(3);
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
            factory,
            orgId,
            totalCapacity: 10,
            startsAt: startsAt,
            occurrenceStatus: occurrenceStatus,
            matchStatus: matchStatus);
        if (authorReservation is { } status)
        {
            await InsertReservationAsync(factory, fixture.OccurrenceId, authorId, status);
        }

        return new Scenario(orgId, orgToken, authorId, authorToken, fixture);
    }

    private static async Task InsertReservationAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body = null)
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

    private static Task<HttpResponseMessage> PostReviewAsync(
        HttpClient client,
        Scenario scenario,
        string token,
        object body) =>
        SendAsync(client, HttpMethod.Post, Path(scenario.Fixture.MatchId, scenario.Fixture.OccurrenceId), token, body);

    private static async Task<string?> ErrorTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("type").GetString();
    }

    private static async Task CleanAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task First_review_is_created_and_resending_updates_the_same_row_keeping_the_first_date()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "ok");

            using var created = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 4, comment = "  Boa   partida\n" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var first = await created.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(4, first.GetProperty("rating").GetInt32());
            Assert.Equal("Boa partida", first.GetProperty("comment").GetString());

            using var updated = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 2, comment = (string?)null });
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var second = await updated.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(first.GetProperty("createdAt").GetDateTimeOffset(), second.GetProperty("createdAt").GetDateTimeOffset());

            var row = Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
            Assert.Equal((short)2, row.Rating);
            Assert.Null(row.Comment);
            Assert.Equal(s.OrganizerId, row.OrganizerId);
            Assert.Equal(s.AuthorId, row.AuthorId);
            Assert.True(row.UpdatedAt >= row.CreatedAt);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Organizer_cannot_review_his_own_match()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "own");

            using var response = await PostReviewAsync(client, s, s.OrganizerToken, new { rating = 5 });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.EndsWith(ReviewRefusals.OwnMatch, await ErrorTypeAsync(response));
            Assert.Empty(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(MatchReservationStatus.Pending)]
    [InlineData(MatchReservationStatus.Waitlisted)]
    [InlineData(MatchReservationStatus.Cancelled)]
    [InlineData(MatchReservationStatus.Removed)]
    [InlineData(MatchReservationStatus.Rejected)]
    public async Task Only_a_confirmed_reservation_can_review(MatchReservationStatus? status)
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, $"np{status}", authorReservation: status);

            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.EndsWith(ReviewRefusals.NotParticipant, await ErrorTypeAsync(response));
            Assert.Empty(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Occurrence_not_ended_yet_is_refused()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "future", past: false);

            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.EndsWith(ReviewRefusals.OccurrenceNotEnded, await ErrorTypeAsync(response));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task End_boundary_accepts_at_the_exact_end_and_refuses_one_second_before()
    {
        var clock = new SettableClock(DateTimeOffset.UtcNow);
        await using var factory = new ReviewsTestFactory(clock);
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "edge", past: false);
            DateTimeOffset endsAt;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                endsAt = (await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == s.Fixture.OccurrenceId)).EndsAt;
            }

            clock.Now = endsAt.AddSeconds(-1);
            using (var before = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 }))
            {
                Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
                Assert.EndsWith(ReviewRefusals.OccurrenceNotEnded, await ErrorTypeAsync(before));
            }

            clock.Now = endsAt;
            using var exact = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 });
            Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelled_occurrence_or_match_is_refused_but_existing_reviews_stay_in_the_average(bool cancelMatch)
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, $"canc{cancelMatch}");
            using (var ok = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 }))
            {
                Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            }

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                if (cancelMatch)
                {
                    await db.Set<Match>().Where(m => m.Id == s.Fixture.MatchId)
                        .ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, MatchStatus.Cancelled));
                }
                else
                {
                    await db.Set<MatchOccurrence>().Where(o => o.Id == s.Fixture.OccurrenceId)
                        .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, MatchOccurrenceStatus.Cancelled));
                }
            }

            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 1 });
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.EndsWith(ReviewRefusals.OccurrenceCancelled, await ErrorTypeAsync(response));

            using var scope2 = factory.Services.CreateScope();
            var rating = await scope2.ServiceProvider.GetRequiredService<IOrganizerRatingLookup>()
                .GetAsync([s.OrganizerId], CancellationToken.None);
            Assert.Equal(new OrganizerRating(5.0m, 1), rating[s.OrganizerId]);
            Assert.Equal((short)5, Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId)).Rating);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Edit_window_is_seven_days_from_the_first_submission()
    {
        var clock = new SettableClock(DateTimeOffset.UtcNow);
        await using var factory = new ReviewsTestFactory(clock);
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "window");
            var t0 = clock.Now;
            using (var created = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 3 }))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            clock.Now = t0.AddDays(7).AddSeconds(-1);
            using (var inside = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 4, comment = "ajuste" }))
            {
                Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
            }

            clock.Now = t0.AddDays(7).AddSeconds(1);
            using (var outside = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 1, comment = "tarde" }))
            {
                Assert.Equal(HttpStatusCode.Conflict, outside.StatusCode);
                Assert.EndsWith(ReviewRefusals.EditWindowClosed, await ErrorTypeAsync(outside));
            }

            var row = Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
            Assert.Equal((short)4, row.Rating);
            Assert.Equal("ajuste", row.Comment);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Edit_window_closes_exactly_at_created_plus_seven_days()
    {
        var clock = new SettableClock(DateTimeOffset.UtcNow);
        await using var factory = new ReviewsTestFactory(clock);
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "exact");
            using (var created = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 3 }))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            var createdAt = Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId)).CreatedAt;
            clock.Now = createdAt.AddDays(7);
            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.EndsWith(ReviewRefusals.EditWindowClosed, await ErrorTypeAsync(response));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    public static TheoryData<object> InvalidBodies() => new()
    {
        new { rating = 0 },
        new { rating = 6 },
        new { rating = -1 },
        new { rating = 3.5 },
        new { rating = "abc" },
        new { comment = "sem nota" },
        new { rating = 5, comment = new string('x', 501) },
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Invalid_payloads_are_400_and_never_echo_the_comment(object body)
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "inv");

            using var response = await PostReviewAsync(client, s, s.AuthorToken, body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.DoesNotContain("xxxxx", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.DoesNotContain("sem nota", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Empty(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData("   \n\t ", null)]
    [InlineData("a​b‮c", "abc")]
    [InlineData("linha1\r\nlinha2\tfim", "linha1 linha2 fim")]
    public async Task Comment_is_sanitized_before_it_is_stored(string input, string? expected)
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "san");

            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5, comment = input });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(expected, Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId)).Comment);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Comment_of_exactly_500_characters_is_accepted_after_sanitizing()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "max");

            using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5, comment = new string('x', 500) + "​" });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Unknown_occurrence_and_occurrence_of_another_match_are_the_same_404()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "nf");
            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, s.OrganizerId, totalCapacity: 5, startsAt: DateTimeOffset.UtcNow.AddHours(-5));

            using var unknown = await SendAsync(client, HttpMethod.Post, Path(s.Fixture.MatchId, Guid.NewGuid()), s.AuthorToken, new { rating = 5 });
            using var crossed = await SendAsync(client, HttpMethod.Post, Path(other.MatchId, s.Fixture.OccurrenceId), s.AuthorToken, new { rating = 5 });
            using var mineUnknown = await SendAsync(client, HttpMethod.Get, Path(s.Fixture.MatchId, Guid.NewGuid(), "/mine"), s.AuthorToken);

            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, crossed.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, mineUnknown.StatusCode);
            Assert.Equal(await unknown.Content.ReadAsStringAsync().ContinueWith(t => ErrorTypeOf(t.Result)), ErrorTypeOf(await crossed.Content.ReadAsStringAsync()));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    private static string? ErrorTypeOf(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("type").GetString();
    }

    [Fact]
    public async Task Anonymous_gets_401_and_unverified_email_gets_403()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        var unverified = UniqueEmail($"{Prefix}-unv");
        emails.Add(unverified);

        try
        {
            var s = await SetupAsync(factory, client, emails, "auth");
            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverified);
            var unverifiedToken = MatchCreationTests.SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);

            foreach (var (method, suffix) in new[] { (HttpMethod.Post, ""), (HttpMethod.Get, "/mine") })
            {
                using var anonymous = await SendAsync(client, method, Path(s.Fixture.MatchId, s.Fixture.OccurrenceId, suffix), null, new { rating = 5 });
                using var forbidden = await SendAsync(client, method, Path(s.Fixture.MatchId, s.Fixture.OccurrenceId, suffix), unverifiedToken, new { rating = 5 });
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            }
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Submissions_are_rate_limited_per_user()
    {
        await using var factory = new ReviewsTestFactory(reviewPermitLimit: "2");
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "rl");

            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 });
                statuses.Add(response.StatusCode);
            }

            Assert.Equal(HttpStatusCode.TooManyRequests, statuses[2]);
            Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses.Take(2));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Two_parallel_first_submissions_leave_one_row()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "par");

            var responses = await Task.WhenAll(
                PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 }),
                PostReviewAsync(client, s, s.AuthorToken, new { rating = 4 }));
            var codes = responses.Select(r => r.StatusCode).Order().ToList();
            foreach (var response in responses)
            {
                response.Dispose();
            }

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], codes);
            Assert.Single(await ReadReviewsAsync(factory, s.Fixture.OccurrenceId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Mine_reports_eligibility_the_own_review_and_never_another_users_review()
    {
        var clock = new SettableClock(DateTimeOffset.UtcNow);
        await using var factory = new ReviewsTestFactory(clock);
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "mine");
            var otherEmail = UniqueEmail($"{Prefix}-mine-oth");
            emails.Add(otherEmail);
            var (otherId, otherToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, otherEmail);
            await InsertReservationAsync(factory, s.Fixture.OccurrenceId, otherId, MatchReservationStatus.Confirmed);
            var minePath = Path(s.Fixture.MatchId, s.Fixture.OccurrenceId, "/mine");

            using (var organizer = await SendAsync(client, HttpMethod.Get, minePath, s.OrganizerToken))
            {
                var body = await organizer.Content.ReadFromJsonAsync<JsonElement>();
                Assert.False(body.GetProperty("canReview").GetBoolean());
                Assert.Equal(ReviewRefusals.OwnMatch, body.GetProperty("reason").GetString());
            }

            using (var before = await SendAsync(client, HttpMethod.Get, minePath, s.AuthorToken))
            {
                var body = await before.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(body.GetProperty("canReview").GetBoolean());
                Assert.Equal(JsonValueKind.Null, body.GetProperty("review").ValueKind);
            }

            var t0 = clock.Now;
            using (var created = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 4, comment = "segredo do autor" }))
            {
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            using (var mine = await SendAsync(client, HttpMethod.Get, minePath, s.AuthorToken))
            {
                var body = await mine.Content.ReadFromJsonAsync<JsonElement>();
                var review = body.GetProperty("review");
                Assert.Equal(4, review.GetProperty("rating").GetInt32());
                Assert.Equal("segredo do autor", review.GetProperty("comment").GetString());
                Assert.True(review.GetProperty("canEdit").GetBoolean());
            }

            using (var others = await SendAsync(client, HttpMethod.Get, minePath, otherToken))
            {
                var raw = await others.Content.ReadAsStringAsync();
                Assert.DoesNotContain("segredo do autor", raw, StringComparison.Ordinal);
                Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(raw).RootElement.GetProperty("review").ValueKind);
            }

            clock.Now = t0.AddDays(8);
            using (var late = await SendAsync(client, HttpMethod.Get, minePath, s.AuthorToken))
            {
                var body = await late.Content.ReadFromJsonAsync<JsonElement>();
                Assert.False(body.GetProperty("canReview").GetBoolean());
                Assert.Equal(ReviewRefusals.EditWindowClosed, body.GetProperty("reason").GetString());
                Assert.False(body.GetProperty("review").GetProperty("canEdit").GetBoolean());
            }
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Dev_move_to_past_makes_a_future_occurrence_reviewable_and_does_not_exist_in_production()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var s = await SetupAsync(factory, client, emails, "dev", past: false);

            using (var before = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 }))
            {
                Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
            }

            using (var move = await client.PostAsync($"/api/v1/dev/occurrences/{s.Fixture.OccurrenceId}/move-to-past", null))
            {
                Assert.Equal(HttpStatusCode.NoContent, move.StatusCode);
            }

            using (var after = await PostReviewAsync(client, s, s.AuthorToken, new { rating = 5 }))
            {
                Assert.Equal(HttpStatusCode.Created, after.StatusCode);
            }

            using var unknown = await client.PostAsync($"/api/v1/dev/occurrences/{Guid.NewGuid()}/move-to-past", null);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }

        await using var production = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var prodClient = production.CreateClient();
        using var prodMove = await prodClient.PostAsync($"/api/v1/dev/occurrences/{Guid.NewGuid()}/move-to-past", null);
        Assert.Equal(HttpStatusCode.NotFound, prodMove.StatusCode);
    }
}
