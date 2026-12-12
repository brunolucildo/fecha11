using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Notifications.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Spec 0020, fatia 2: API de assinatura de Web Push (<c>public-key</c>, <c>PUT</c>/<c>DELETE
/// subscription</c>) e fail-closed das variáveis VAPID fora de Development.
/// </summary>
public sealed class PushSubscriptionApiTests
{
    private const string Prefix = "psh-api";
    private const string P256dh = "BNcRdreALRFXTkOOUHK1EtK2wtaz5Ry4YfYCA_0QTpQtUbVlUls0VJXg7A8u-Ts1XbjhazAkj7I99e8QcYP7DkM";
    private const string Auth = "tBHItJI5svbpez7KI4CCXg";
    private const string SubscriptionPath = "/api/v1/me/push/subscription";

    internal static string NewEndpoint() => $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}";

    internal static HttpRequestMessage Request(HttpMethod method, string path, string? token, object? body = null)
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

        return request;
    }

    internal static object Subscription(string endpoint, string? p256dh = P256dh, string? auth = Auth) =>
        new { endpoint, keys = new { p256dh, auth } };

    private static async Task<List<PushSubscription>> ReadAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>()
            .Set<PushSubscription>().AsNoTracking().Where(s => s.UserId == userId).ToListAsync();
    }

    [Fact]
    public async Task Public_key_requires_a_verified_user_and_returns_the_vapid_public_key()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var verified = UniqueEmail($"{Prefix}-key");
        var unverified = UniqueEmail($"{Prefix}-key-unv");

        try
        {
            var (_, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, verified);
            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverified);
            var unverifiedToken = MatchCreationTests.SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);

            using var anonymous = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/me/push/public-key", null));
            using var forbidden = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/me/push/public-key", unverifiedToken));
            using var ok = await client.SendAsync(Request(HttpMethod.Get, "/api/v1/me/push/public-key", token));

            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal(DefaultTestVapidPublicKey, (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("publicKey").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, verified);
            await MatchCreationTests.CleanupAsync(factory, unverified);
        }
    }

    [Fact]
    public async Task Put_registers_updates_and_transfers_a_subscription_by_endpoint()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{Prefix}-put-a");
        var emailB = UniqueEmail($"{Prefix}-put-b");

        try
        {
            var (userA, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, tokenB) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var endpoint = NewEndpoint();

            using (var first = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, tokenA, Subscription(endpoint))))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var created = Assert.Single(await ReadAsync(factory, userA));
            Assert.Equal(endpoint, created.Endpoint);

            // Repetir o PUT é idempotente: mesma linha, LastSeenAt avança.
            await Task.Delay(20);
            using (await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, tokenA, Subscription(endpoint))))
            {
            }

            var again = Assert.Single(await ReadAsync(factory, userA));
            Assert.Equal(created.Id, again.Id);
            Assert.True(again.LastSeenAt > created.LastSeenAt);

            // O mesmo navegador passa a outro usuário: a linha troca de dono, sem duplicar.
            using (await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, tokenB, Subscription(endpoint))))
            {
            }

            Assert.Empty(await ReadAsync(factory, userA));
            Assert.Equal(endpoint, Assert.Single(await ReadAsync(factory, userB)).Endpoint);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://evil.example.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com.evil.example/fcm/send/abc")]
    [InlineData("https://evilfcm.googleapis.com/x")]
    [InlineData("https://notfcm.googleapis.com.attacker.test/x")]
    [InlineData("https://user:pass@fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/abc")]
    [InlineData("https://127.0.0.1/fcm/send/abc")]
    [InlineData("https://[::1]/fcm/send/abc")]
    [InlineData("https://localhost/fcm/send/abc")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc#frag")]
    [InlineData("ftp://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("não é uma url")]
    [InlineData("")]
    public async Task Put_refuses_endpoints_outside_the_push_service_allowlist(string endpoint)
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-ssrf");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);

            using var response = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token, Subscription(endpoint)));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("invalid-push-subscription", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Empty(await ReadAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("subdomain")]
    public async Task Put_accepts_known_push_services_and_their_subdomains(string kind)
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-ok-{kind}");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoint = kind == "accepted"
                ? "https://web.push.apple.com/QGxyz"
                : "https://updates.push.services.mozilla.com/wpush/v2/abc";

            using var response = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token, Subscription(endpoint)));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Single(await ReadAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData(null, "tBHItJI5svbpez7KI4CCXg")]
    [InlineData("", "tBHItJI5svbpez7KI4CCXg")]
    [InlineData("não-base64!!", "tBHItJI5svbpez7KI4CCXg")]
    [InlineData("AAAA", "tBHItJI5svbpez7KI4CCXg")]
    [InlineData(P256dh, null)]
    [InlineData(P256dh, "AAAA")]
    public async Task Put_refuses_malformed_keys(string? p256dh, string? auth)
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-keys");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);

            using var response = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token, Subscription(NewEndpoint(), p256dh, auth)));
            using var noBody = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, noBody.StatusCode);
            Assert.Empty(await ReadAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Put_requires_authentication_and_a_verified_email()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-auth");

        try
        {
            var userId = await MatchCreationTests.RegisterAsync(client, email);
            var unverifiedToken = MatchCreationTests.SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var anonymous = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, null, Subscription(NewEndpoint())));
            using var forbidden = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, unverifiedToken, Subscription(NewEndpoint())));
            using var deleteAnonymous = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, null, new { endpoint = NewEndpoint() }));

            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, deleteAnonymous.StatusCode);
            Assert.Empty(await ReadAsync(factory, userId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Delete_is_idempotent_removes_only_my_device_and_never_another_users()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{Prefix}-del-a");
        var emailB = UniqueEmail($"{Prefix}-del-b");

        try
        {
            var (userA, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, tokenB) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var phone = NewEndpoint();
            var laptop = NewEndpoint();
            var theirs = NewEndpoint();
            foreach (var (token, endpoint) in new[] { (tokenA, phone), (tokenA, laptop), (tokenB, theirs) })
            {
                using var put = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token, Subscription(endpoint)));
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            }

            // R5: dois dispositivos do mesmo usuário; apagar um não afeta o outro.
            using (var removed = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, tokenA, new { endpoint = phone })))
            {
                Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            }

            Assert.Equal(laptop, Assert.Single(await ReadAsync(factory, userA)).Endpoint);

            // Idempotente, e apagar o endpoint de outro usuário mantém a assinatura dele.
            using (var again = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, tokenA, new { endpoint = phone })))
            using (var foreign = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, tokenA, new { endpoint = theirs })))
            using (var empty = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, tokenA, new { })))
            {
                Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, foreign.StatusCode);
                Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
            }

            Assert.Equal(theirs, Assert.Single(await ReadAsync(factory, userB)).Endpoint);
            Assert.Single(await ReadAsync(factory, userA));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Each_user_keeps_at_most_ten_subscriptions_dropping_the_oldest()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-cap");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var endpoints = Enumerable.Range(0, 12).Select(_ => NewEndpoint()).ToList();
            foreach (var endpoint in endpoints)
            {
                using var put = await client.SendAsync(Request(HttpMethod.Put, SubscriptionPath, token, Subscription(endpoint)));
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                await Task.Delay(5);
            }

            var kept = (await ReadAsync(factory, userId)).Select(s => s.Endpoint).ToList();
            Assert.Equal(10, kept.Count);
            Assert.DoesNotContain(endpoints[0], kept);
            Assert.DoesNotContain(endpoints[1], kept);
            Assert.Contains(endpoints[11], kept);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Rate_limit_returns_429_per_user()
    {
        await using var baseFactory = new NotificationTestFactory();
        await using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:PushSubscriptions:PermitLimit", "2"));
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-rate");

        try
        {
            var (_, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await client.SendAsync(Request(HttpMethod.Delete, SubscriptionPath, token, new { endpoint = NewEndpoint() }));
                statuses.Add(response.StatusCode);
            }

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.TooManyRequests], statuses);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    private sealed class ProductionFactory(string? publicKey, string? privateKey, string? subject, string? allowedHosts = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RESEND_API_KEY", "re_teste_chave_falsa");
            builder.UseSetting("FRONTEND_URL", DefaultTestFrontendUrl);
            UseDefaultSupabaseSettings(builder);
            builder.UseSetting("VAPID_PUBLIC_KEY", publicKey ?? "");
            builder.UseSetting("VAPID_PRIVATE_KEY", privateKey ?? "");
            builder.UseSetting("VAPID_SUBJECT", subject ?? "");
            if (allowedHosts is not null)
            {
                builder.UseSetting("Push:AllowedEndpointHosts:0", allowedHosts);
            }
        }
    }

    [Theory]
    [InlineData(null, DefaultTestVapidPrivateKey, "mailto:a@b.test")]
    [InlineData(DefaultTestVapidPublicKey, null, "mailto:a@b.test")]
    [InlineData(DefaultTestVapidPublicKey, DefaultTestVapidPrivateKey, null)]
    [InlineData("não-é-base64!!", DefaultTestVapidPrivateKey, "mailto:a@b.test")]
    [InlineData("AAAA", DefaultTestVapidPrivateKey, "mailto:a@b.test")]
    [InlineData(DefaultTestVapidPublicKey, "AAAA", "mailto:a@b.test")]
    [InlineData(DefaultTestVapidPublicKey, DefaultTestVapidPrivateKey, "http://insegura.test")]
    [InlineData(DefaultTestVapidPublicKey, DefaultTestVapidPrivateKey, "fecha11")]
    public void Production_host_does_not_start_without_valid_vapid_settings(string? publicKey, string? privateKey, string? subject)
    {
        using var factory = new ProductionFactory(publicKey, privateKey, subject);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("VAPID_PUBLIC_KEY", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("https://fcm.googleapis.com")]
    [InlineData("fcm.googleapis.com:443")]
    public void Allowlist_entries_must_be_plain_dns_names(string host)
    {
        using var factory = new ProductionFactory(DefaultTestVapidPublicKey, DefaultTestVapidPrivateKey, "mailto:a@b.test", host);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Push:AllowedEndpointHosts", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_host_starts_with_valid_vapid_settings()
    {
        using var factory = new ProductionFactory(DefaultTestVapidPublicKey, DefaultTestVapidPrivateKey, "mailto:a@b.test");

        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }
}
