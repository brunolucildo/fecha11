using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Matches;
using Microsoft.AspNetCore.Mvc.Testing;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Limite de partidas ativas sem assinatura (spec 0029, R1/R2): só com a cobrança ligada e só bloqueia criar.</summary>
public sealed class MatchLimitTests : IAsyncLifetime
{
    private const string LimitType = "https://fecha11.app/errors/match-limit-reached";
    private readonly List<string> _emails = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_emails.Count == 0)
        {
            return;
        }

        using var factory = new BillingTestFactory();
        foreach (var email in _emails)
        {
            await CleanupAsync(factory, email);
        }
    }

    private async Task<(Guid Id, string Token)> OrganizerAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        var email = UniqueEmail("limit");
        _emails.Add(email);
        return await CreateVerifiedUserAsync(factory, client, email);
    }

    private static async Task<HttpStatusCode> CreateAsync(HttpClient client, string token, Dictionary<string, object?>? body = null)
    {
        using var response = await PostMatchAsync(client, body ?? ValidBody(), token);
        return response.StatusCode;
    }

    private static async Task<HttpResponseMessage> CancelAsync(HttpClient client, string token, Guid matchId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Without_provider_there_is_no_limit()
    {
        using var factory = new BillingTestFactory(provider: null, secret: null);
        var client = factory.CreateClient();
        var (_, token) = await OrganizerAsync(factory, client);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, token));
        }
    }

    [Fact]
    public async Task Fourth_match_is_blocked_and_cancelling_one_frees_a_slot()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (_, token) = await OrganizerAsync(factory, client);

        Guid firstId = Guid.Empty;
        for (var i = 0; i < 3; i++)
        {
            using var created = await PostMatchAsync(client, ValidBody(), token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            if (i == 0)
            {
                firstId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            }
        }

        using var blocked = await PostMatchAsync(client, ValidBody(), token);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal(LimitType, (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString());

        // Cancelar uma partida libera uma vaga no limite.
        Assert.Equal(HttpStatusCode.OK, (await CancelAsync(client, token, firstId)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, token));
    }

    [Fact]
    public async Task Recurring_series_counts_as_one_match()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (_, token) = await OrganizerAsync(factory, client);

        Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, token, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4)));
        Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, token));
        Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, token));
        Assert.Equal(HttpStatusCode.Conflict, await CreateAsync(client, token));
    }

    [Fact]
    public async Task Subscriber_is_not_limited_and_limit_is_per_organizer()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (_, subscriber) = await OrganizerAsync(factory, client);
        var (_, other) = await OrganizerAsync(factory, client);

        var checkout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/dev/billing/complete-checkout");
        checkout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", subscriber);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(checkout)).StatusCode);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, subscriber));
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Created, await CreateAsync(client, other));
        }

        Assert.Equal(HttpStatusCode.Conflict, await CreateAsync(client, other));
    }

    [Fact]
    public async Task Concurrent_creations_never_exceed_the_limit()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (_, token) = await OrganizerAsync(factory, client);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => CreateAsync(client, token)));

        Assert.Equal(3, results.Count(status => status == HttpStatusCode.Created));
        Assert.Equal(3, results.Count(status => status == HttpStatusCode.Conflict));
    }
}
