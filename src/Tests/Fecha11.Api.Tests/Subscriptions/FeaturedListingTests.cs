using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Destaque na busca (spec 0029, R4/R7): assinante primeiro dentro da ordenação escolhida; desligado, tudo igual.</summary>
public sealed class FeaturedListingTests : IAsyncLifetime
{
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

    private async Task<(Guid Id, string Token)> UserAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        var email = UniqueEmail("feat");
        _emails.Add(email);
        return await CreateVerifiedUserAsync(factory, client, email);
    }

    private static async Task<string> CreateMatchAsync(HttpClient client, string token, string name, DateTimeOffset start)
    {
        var body = ValidBody();
        body["name"] = name;
        body["startsAt"] = start;
        body["endsAt"] = start.AddHours(1);
        using var response = await PostMatchAsync(client, body, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return name;
    }

    private static async Task<JsonElement[]> ListAsync(HttpClient client, string token, string date, string? sortBy = null)
    {
        var path = $"/api/v1/matches?startsOnDate={date}&pageSize=50" + (sortBy is null ? string.Empty : $"&sortBy={sortBy}");
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. json.GetProperty("items").EnumerateArray().Select(item => item.Clone())];
    }

    [Fact]
    public async Task Subscriber_comes_first_within_ordering_and_is_flagged_only_when_billing_is_on()
    {
        using var billing = new BillingTestFactory();
        var client = billing.CreateClient();
        var (_, plain) = await UserAsync(billing, client);
        var (_, subscriber) = await UserAsync(billing, client);

        var day = DateTime.UtcNow.Date.AddDays(700 + Random.Shared.Next(0, 300));
        var date = day.ToString("yyyy-MM-dd");
        var early = await CreateMatchAsync(client, plain, "Sem destaque cedo", new DateTimeOffset(day.AddHours(18), TimeSpan.Zero));
        var late = await CreateMatchAsync(client, subscriber, "Com destaque tarde", new DateTimeOffset(day.AddHours(22), TimeSpan.Zero));

        // Antes de assinar: ordem normal (mais cedo primeiro), ninguém destacado.
        var before = await ListAsync(client, plain, date);
        Assert.Equal([early, late], before.Select(i => i.GetProperty("name").GetString()!).ToArray());
        Assert.All(before, i => Assert.False(i.GetProperty("isFeatured").GetBoolean()));

        var checkout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/dev/billing/complete-checkout");
        checkout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", subscriber);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(checkout)).StatusCode);

        foreach (var sort in new string?[] { null, "soon", "recent", "availability" })
        {
            var after = await ListAsync(client, plain, date, sort);
            Assert.Equal(2, after.Length);
            Assert.Equal(late, after[0].GetProperty("name").GetString());
            Assert.True(after[0].GetProperty("isFeatured").GetBoolean());
            Assert.False(after[1].GetProperty("isFeatured").GetBoolean());
        }

        // A contagem não muda com o destaque.
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/matches?startsOnDate={date}&pageSize=50");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", plain);
        var page = await (await client.SendAsync(request)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());

        // Mesmo banco, cobrança desligada: sem destaque e na ordem normal.
        using var off = new BillingTestFactory(provider: null, secret: null);
        var offClient = off.CreateClient();
        var disabled = await ListAsync(offClient, plain, date);
        Assert.Equal([early, late], disabled.Select(i => i.GetProperty("name").GetString()!).ToArray());
        Assert.All(disabled, i => Assert.False(i.GetProperty("isFeatured").GetBoolean()));
    }
}
