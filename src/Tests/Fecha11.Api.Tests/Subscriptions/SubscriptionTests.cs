using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Domain;
using Fecha11.Shared.Contracts.Subscriptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Host de teste da assinatura (spec 0029): Development com o gateway simulado ligado (ou desligado, por padrão).</summary>
internal sealed class BillingTestFactory(string? provider = "Fake", string? secret = "test-webhook-secret") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        // Ausente vira None/vazio (e não "não definido"): senão user-secrets da máquina do dev
        // (ex.: Billing:Provider=Stripe) vazariam para o host de teste.
        builder.UseSetting("Billing:Provider", provider ?? "None");
        builder.UseSetting("Billing:WebhookSecret", secret ?? string.Empty);

        builder.UseSetting("Billing:PlanPriceLabel", "R$ 0,00/mês (teste)");
        builder.UseSetting("RateLimiting:SubscriptionActions:PermitLimit", "1000");
        builder.UseSetting("RateLimiting:BillingWebhook:PermitLimit", "1000");
    }
}

/// <summary>Assinatura do organizador (spec 0029, ADR 0033): checkout simulado, cancelamento, webhook seguro e idempotente.</summary>
public sealed class SubscriptionTests : IAsyncLifetime
{
    private const string Base = "/api/v1/me/subscription";
    private const string Webhook = "/api/v1/billing/webhook";
    private const string Secret = "test-webhook-secret";
    private readonly List<string> _emails = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_emails.Count == 0)
        {
            return;
        }

        using var factory = new BillingTestFactory();
        await Fecha11.Api.Tests.Identity.RegistrationTestCleanup.DeleteUsersAsync(factory, [.. _emails]);
    }

    private async Task<(Guid Id, string Token)> UserAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        var email = UniqueEmail("sub");
        _emails.Add(email);
        return await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
    }

    private static Task<HttpResponseMessage> CallAsync(HttpClient client, HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Webhook) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null)
        {
            request.Headers.Add("X-Billing-Signature", signature);
        }

        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> CompleteCheckoutAsync(HttpClient client, string token) => CallAsync(client, HttpMethod.Post, "/api/v1/dev/billing/complete-checkout", token);

    [Fact]
    public async Task Provider_none_by_default_disables_everything()
    {
        using var factory = new BillingTestFactory(provider: null, secret: null);
        var client = factory.CreateClient();
        var (_, token) = await UserAsync(factory, client);

        var state = await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.False(state.GetProperty("enabled").GetBoolean());
        Assert.False(state.GetProperty("entitled").GetBoolean());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await CallAsync(client, HttpMethod.Post, Base + "/checkout", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostWebhookAsync(client, "{}", "t=1,v1=00")).StatusCode);

        var lookup = factory.Services.CreateScope().ServiceProvider.GetRequiredService<IOrganizerSubscriptionLookup>();
        Assert.False(lookup.IsEnabled);
        Assert.Empty(await lookup.GetEntitledUserIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Requires_authentication()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallAsync(client, HttpMethod.Get, Base, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallAsync(client, HttpMethod.Post, Base + "/checkout", null)).StatusCode);
    }

    [Fact]
    public async Task Subscribe_flow_grants_entitlement_hides_gateway_ids_and_blocks_second_checkout()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (userId, token) = await UserAsync(factory, client);

        var before = await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.True(before.GetProperty("enabled").GetBoolean());
        Assert.False(before.GetProperty("entitled").GetBoolean());
        Assert.Equal("none", before.GetProperty("status").GetString());
        Assert.Equal(3, before.GetProperty("freeMatchLimit").GetInt32());

        var checkout = await CallAsync(client, HttpMethod.Post, Base + "/checkout", token);
        Assert.Equal(HttpStatusCode.OK, checkout.StatusCode);
        Assert.False(string.IsNullOrEmpty((await JsonAsync(checkout)).GetProperty("checkoutUrl").GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, token)).StatusCode);

        var response = await CallAsync(client, HttpMethod.Get, Base, token);
        var raw = await response.Content.ReadAsStringAsync();
        var after = JsonDocument.Parse(raw).RootElement;
        Assert.True(after.GetProperty("entitled").GetBoolean());
        Assert.Equal("active", after.GetProperty("status").GetString());
        Assert.False(after.GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.DoesNotContain("fake_", raw);
        Assert.DoesNotContain("gateway", raw, StringComparison.OrdinalIgnoreCase);

        var second = await CallAsync(client, HttpMethod.Post, Base + "/checkout", token);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("https://fecha11.app/errors/already-subscribed", (await JsonAsync(second)).GetProperty("type").GetString());

        using var scope = factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IOrganizerSubscriptionLookup>();
        Assert.True(await lookup.IsEntitledAsync(userId, CancellationToken.None));
        Assert.Contains(userId, await lookup.GetEntitledUserIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_keeps_benefit_until_period_end_and_is_idempotent()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var (_, token) = await UserAsync(factory, client);

        var none = await CallAsync(client, HttpMethod.Post, Base + "/cancel", token);
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("https://fecha11.app/errors/no-active-subscription", (await JsonAsync(none)).GetProperty("type").GetString());

        await CompleteCheckoutAsync(client, token);
        Assert.Equal(HttpStatusCode.NoContent, (await CallAsync(client, HttpMethod.Post, Base + "/cancel", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await CallAsync(client, HttpMethod.Post, Base + "/cancel", token)).StatusCode);

        var state = await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.True(state.GetProperty("entitled").GetBoolean());
        Assert.True(state.GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, state.GetProperty("currentPeriodEnd").ValueKind);
    }

    [Fact]
    public async Task Webhook_rejects_missing_wrong_or_stale_signature()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var (body, _) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionUpdated, "fake_sub_x", null);

        Assert.Equal(HttpStatusCode.BadRequest, (await PostWebhookAsync(client, body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostWebhookAsync(client, body, "t=1,v1=deadbeef")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostWebhookAsync(client, body, WebhookSignature.Sign("outro-segredo", DateTimeOffset.UtcNow, body))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PostWebhookAsync(client, body, WebhookSignature.Sign(Secret, DateTimeOffset.UtcNow.AddMinutes(-30), body))).StatusCode);

        // Corpo adulterado depois de assinado.
        var (_, signature) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionUpdated, "fake_sub_x", null);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostWebhookAsync(client, body, signature)).StatusCode);
    }

    [Fact]
    public async Task Webhook_rejects_oversized_body()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var body = new string('x', 70 * 1024);
        var response = await PostWebhookAsync(client, body, WebhookSignature.Sign(Secret, DateTimeOffset.UtcNow, body));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Webhook_unknown_type_is_accepted_without_effect_and_duplicate_event_is_idempotent()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);

        var (unknownBody, unknownSig) = gateway.CreateSignedEvent("invoice.created", "fake_sub_y", userId);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, unknownBody, unknownSig)).StatusCode);

        var subscriptionId = gateway.StartSubscription(userId);
        var (body, signature) = gateway.CreateSignedEvent(BillingEventTypes.CheckoutCompleted, subscriptionId, userId, "evt_dup");
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, body, signature)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, body, signature)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        Assert.Equal(1, await db.Set<OrganizerSubscription>().CountAsync(s => s.UserId == userId));
        Assert.Equal(1, await db.Set<BillingWebhookEvent>().CountAsync(e => e.EventId == "evt_dup"));
        Assert.True((await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token))).GetProperty("entitled").GetBoolean());
        await db.Set<BillingWebhookEvent>().Where(e => e.EventId == "evt_dup").ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Webhook_applies_gateway_state_not_the_body_and_ignores_unknown_subscriptions()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        await CompleteCheckoutAsync(client, token);

        // O corpo diz "encerrada", mas o gateway ainda diz ativa: vale o gateway.
        string subscriptionId;
        using (var scope = factory.Services.CreateScope())
        {
            subscriptionId = await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
                .Where(s => s.UserId == userId).Select(s => s.GatewaySubscriptionId).SingleAsync();
        }

        var (endedBody, endedSig) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionEnded, subscriptionId, userId);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, endedBody, endedSig)).StatusCode);
        Assert.True((await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token))).GetProperty("entitled").GetBoolean());

        // Assinatura que o gateway não conhece: 200 sem efeito.
        var (ghostBody, ghostSig) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionUpdated, "fake_sub_inexistente", userId);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, ghostBody, ghostSig)).StatusCode);
    }

    [Fact]
    public async Task Gateway_past_due_keeps_grace_and_ended_removes_benefit()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        await CompleteCheckoutAsync(client, token);

        string subscriptionId;
        using (var scope = factory.Services.CreateScope())
        {
            subscriptionId = await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
                .Where(s => s.UserId == userId).Select(s => s.GatewaySubscriptionId).SingleAsync();
        }

        gateway.SetState(subscriptionId, s => s with { Status = GatewaySubscriptionStatus.PastDue });
        var (pastBody, pastSig) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionUpdated, subscriptionId, userId);
        await PostWebhookAsync(client, pastBody, pastSig);
        var past = await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.True(past.GetProperty("entitled").GetBoolean());
        Assert.Equal("pastdue", past.GetProperty("status").GetString());

        gateway.SetState(subscriptionId, s => s with { Status = GatewaySubscriptionStatus.Ended, EndedByPaymentFailure = true });
        var (endBody, endSig) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionEnded, subscriptionId, userId);
        await PostWebhookAsync(client, endBody, endSig);
        var ended = await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.False(ended.GetProperty("entitled").GetBoolean());
        Assert.Equal("ended", ended.GetProperty("status").GetString());

        using var scope2 = factory.Services.CreateScope();
        Assert.DoesNotContain(userId, await scope2.ServiceProvider.GetRequiredService<IOrganizerSubscriptionLookup>().GetEntitledUserIdsAsync(CancellationToken.None));

        // Encerrada: pode assinar de novo (a mesma linha do usuário é reaproveitada).
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(client, HttpMethod.Post, Base + "/checkout", token)).StatusCode);
        await CompleteCheckoutAsync(client, token);
        Assert.True((await JsonAsync(await CallAsync(client, HttpMethod.Get, Base, token))).GetProperty("entitled").GetBoolean());
    }

    [Fact]
    public async Task Reconciliation_job_ends_overdue_subscription_and_notifies_once()
    {
        using var factory = new BillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        await CompleteCheckoutAsync(client, token);

        string subscriptionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            subscriptionId = await db.Set<OrganizerSubscription>().Where(s => s.UserId == userId).Select(s => s.GatewaySubscriptionId).SingleAsync();
            // Período vencido há 1 dia, sem nenhum webhook: só o job traz o estado real.
            await db.Set<OrganizerSubscription>().Where(s => s.UserId == userId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.CurrentPeriodEnd, DateTimeOffset.UtcNow.AddDays(-1)));
        }

        gateway.SetState(subscriptionId, s => s with
        {
            Status = GatewaySubscriptionStatus.Ended,
            EndedByPaymentFailure = true,
            CurrentPeriodEnd = DateTimeOffset.UtcNow.AddDays(-1),
        });

        for (var run = 0; run < 2; run++)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ReconcileSubscriptionsJob>().ExecuteAsync(CancellationToken.None);
        }

        using var verify = factory.Services.CreateScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        Assert.Equal(SubscriptionStatus.Ended, await verifyDb.Set<OrganizerSubscription>().Where(s => s.UserId == userId).Select(s => s.Status).SingleAsync());
        Assert.Equal(1, await verifyDb.Set<Fecha11.Modules.Notifications.Domain.Notification>()
            .CountAsync(n => n.UserId == userId && n.Type == Fecha11.Shared.Contracts.Notifications.NotificationTypes.SubscriptionPaymentFailed));
    }

    [Theory]
    [InlineData("Desconhecido", "segredo")]
    [InlineData("Fake", null)]
    public void Invalid_billing_configuration_fails_startup(string provider, string? secret)
    {
        using var factory = new BillingTestFactory(provider, secret);
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Entitlement_respects_period_cancel_and_grace()
    {
        var now = DateTimeOffset.UtcNow;
        var grace = TimeSpan.FromDays(3);

        OrganizerSubscription Sub(SubscriptionStatus status, DateTimeOffset end, bool cancel = false) =>
            new() { Status = status, CurrentPeriodEnd = end, CancelAtPeriodEnd = cancel };

        Assert.False(SubscriptionEntitlement.IsEntitled(null, now, grace));
        Assert.True(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.Active, now.AddDays(10)), now, grace));
        Assert.True(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.PastDue, now.AddDays(-2)), now, grace));
        Assert.False(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.PastDue, now.AddDays(-4)), now, grace));
        Assert.True(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.Active, now.AddDays(1), cancel: true), now, grace));
        Assert.False(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.Active, now.AddHours(-1), cancel: true), now, grace));
        Assert.False(SubscriptionEntitlement.IsEntitled(Sub(SubscriptionStatus.Ended, now.AddDays(10)), now, grace));
    }

    [Fact]
    public void Webhook_signature_roundtrip_and_tamper_detection()
    {
        var now = DateTimeOffset.UtcNow;
        var header = WebhookSignature.Sign("s", now, "corpo");
        Assert.True(WebhookSignature.Verify("s", header, "corpo", now));
        Assert.False(WebhookSignature.Verify("s", header, "corpo!", now));
        Assert.False(WebhookSignature.Verify("outro", header, "corpo", now));
        Assert.False(WebhookSignature.Verify("s", header, "corpo", now.AddMinutes(10)));
        Assert.False(WebhookSignature.Verify("s", null, "corpo", now));
    }
}
