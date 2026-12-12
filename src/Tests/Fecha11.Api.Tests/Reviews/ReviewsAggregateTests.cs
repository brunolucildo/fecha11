using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Microsoft.AspNetCore.Mvc.Testing;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Reviews.ReviewsTestSupport;

namespace Fecha11.Api.Tests.Reviews;

/// <summary>Spec 0021, fatia 3: nota agregada em detalhes/listagem e <c>GET /me/reviews/received</c>.</summary>
public sealed class ReviewsAggregateTests
{
    private const string Prefix = "rev-agg";

    private static async Task<JsonElement> GetAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<(Guid Id, string Token)> UserAsync(WebApplicationFactory<Program> factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"{Prefix}-{name}");
        emails.Add(email);
        return await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
    }

    [Fact]
    public async Task Details_and_listing_show_the_organizer_average_and_never_ids_or_comments()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var (orgId, _) = await UserAsync(factory, client, emails, "org");
            var (otherOrgId, _) = await UserAsync(factory, client, emails, "org2");
            var (a, _) = await UserAsync(factory, client, emails, "a");
            var (b, _) = await UserAsync(factory, client, emails, "b");
            var (c, viewerToken) = await UserAsync(factory, client, emails, "c");

            var day = DateTimeOffset.UtcNow.AddDays(400 + Random.Shared.Next(1, 300)).Date.AddHours(15);
            var startsAt = new DateTimeOffset(day, TimeSpan.Zero);
            var withRatings = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: startsAt);
            var series = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: startsAt.AddHours(1));
            var noRatings = await ReservationTestSupport.InsertOccurrenceAsync(factory, otherOrgId, 10, startsAt: startsAt.AddHours(2));

            // Notas 5, 4 (partida A) e 4 (partida B do mesmo organizador) → média 4,3 sobre 3 avaliações.
            await InsertReviewAsync(factory, withRatings.OccurrenceId, a, orgId, 5, "segredo-a");
            await InsertReviewAsync(factory, withRatings.OccurrenceId, b, orgId, 4, "segredo-b");
            await InsertReviewAsync(factory, series.OccurrenceId, a, orgId, 4);

            var details = await GetAsync(client, $"/api/v1/matches/{withRatings.MatchId}", viewerToken);
            var rating = details.GetProperty("organizerRating");
            Assert.Equal(4.3m, rating.GetProperty("average").GetDecimal());
            Assert.Equal(3, rating.GetProperty("count").GetInt32());

            var emptyDetails = await GetAsync(client, $"/api/v1/matches/{noRatings.MatchId}", viewerToken);
            Assert.Equal(JsonValueKind.Null, emptyDetails.GetProperty("organizerRating").ValueKind);

            var date = DateOnly.FromDateTime(startsAt.UtcDateTime).ToString("yyyy-MM-dd");
            var listJson = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/v1/matches?startsOnDate={date}&pageSize=50")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", viewerToken) },
            });
            var raw = await listJson.Content.ReadAsStringAsync();
            var list = JsonDocument.Parse(raw).RootElement;
            var items = list.GetProperty("items").EnumerateArray().ToList();
            var cardA = items.Single(i => i.GetProperty("matchId").GetGuid() == withRatings.MatchId);
            var cardNone = items.Single(i => i.GetProperty("matchId").GetGuid() == noRatings.MatchId);
            Assert.Equal(4.3m, cardA.GetProperty("organizerRating").GetProperty("average").GetDecimal());
            Assert.Equal(JsonValueKind.Null, cardNone.GetProperty("organizerRating").ValueKind);

            foreach (var body in new[] { raw, details.GetRawText() })
            {
                Assert.DoesNotContain("segredo-a", body, StringComparison.Ordinal);
                Assert.DoesNotContain("segredo-b", body, StringComparison.Ordinal);
                Assert.DoesNotContain(orgId.ToString(), body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(a.ToString(), body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("organizerId", body, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("authorId", body, StringComparison.OrdinalIgnoreCase);
            }

            // Preview anônimo não ganha a nota (spec 0021, A8).
            using var preview = await client.GetAsync($"/api/v1/matches/{withRatings.MatchId}/preview");
            Assert.DoesNotContain("rating", (await preview.Content.ReadAsStringAsync()).ToLowerInvariant(), StringComparison.Ordinal);
            _ = c;
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Received_lists_only_my_reviews_without_author_and_paginates()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var (orgId, orgToken) = await UserAsync(factory, client, emails, "rorg");
            var (otherOrgId, otherOrgToken) = await UserAsync(factory, client, emails, "rorg2");
            var (a, authorToken) = await UserAsync(factory, client, emails, "ra");
            var past = DateTimeOffset.UtcNow.AddDays(-3);
            var mine = new List<ReservationTestSupport.Fixture>();
            for (var i = 0; i < 3; i++)
            {
                mine.Add(await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, 10, startsAt: past.AddHours(-i * 5)));
            }

            var other = await ReservationTestSupport.InsertOccurrenceAsync(factory, otherOrgId, 10, startsAt: past);
            for (var i = 0; i < 3; i++)
            {
                await InsertReviewAsync(factory, mine[i].OccurrenceId, a, orgId, (short)(5 - i), $"comentario-{i}", past.AddMinutes(i));
            }

            await InsertReviewAsync(factory, other.OccurrenceId, a, otherOrgId, 1, "do-outro");

            var page1 = await GetAsync(client, "/api/v1/me/reviews/received?page=1&pageSize=2", orgToken);
            Assert.Equal(3, page1.GetProperty("totalCount").GetInt32());
            Assert.True(page1.GetProperty("hasNextPage").GetBoolean());
            Assert.Equal(4.0m, page1.GetProperty("average").GetDecimal());
            var first = page1.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, first.Count);
            Assert.Equal("comentario-2", first[0].GetProperty("comment").GetString());
            Assert.Equal("Fixture solicitação 0010", first[0].GetProperty("matchName").GetString());

            var page2 = await GetAsync(client, "/api/v1/me/reviews/received?page=2&pageSize=2", orgToken);
            Assert.Single(page2.GetProperty("items").EnumerateArray());
            Assert.False(page2.GetProperty("hasNextPage").GetBoolean());

            var raw = page1.GetRawText() + page2.GetRawText();
            Assert.DoesNotContain("do-outro", raw, StringComparison.Ordinal);
            Assert.DoesNotContain(a.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("authorId", raw, StringComparison.OrdinalIgnoreCase);

            // pageSize acima do máximo é limitado a 50.
            var capped = await GetAsync(client, "/api/v1/me/reviews/received?pageSize=500", orgToken);
            Assert.Equal(50, capped.GetProperty("pageSize").GetInt32());

            // O autor (que não é organizador) e o outro organizador só veem o que lhes cabe.
            var authorView = await GetAsync(client, "/api/v1/me/reviews/received", authorToken);
            Assert.Equal(0, authorView.GetProperty("totalCount").GetInt32());
            Assert.Equal(JsonValueKind.Null, authorView.GetProperty("average").ValueKind);
            var otherView = await GetAsync(client, "/api/v1/me/reviews/received", otherOrgToken);
            Assert.Equal(1, otherView.GetProperty("totalCount").GetInt32());
            Assert.DoesNotContain("comentario-", otherView.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Received_requires_authentication_and_a_verified_email()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var unverified = UniqueEmail($"{Prefix}-unv");

        try
        {
            using var anonymous = await client.GetAsync("/api/v1/me/reviews/received");
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var id = await MatchCreationTests.RegisterAsync(client, unverified);
            var token = MatchCreationTests.SignAccessToken(id, DefaultTestJwtSigningKey);
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me/reviews/received");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var forbidden = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, unverified);
        }
    }
}
