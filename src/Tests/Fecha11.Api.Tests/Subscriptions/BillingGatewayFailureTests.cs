using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>
/// Decorator de <see cref="IBillingGateway"/> que delega ao <see cref="FakeBillingGateway"/> e lança
/// <see cref="BillingGatewayException"/> conforme as flags (simula Stripe fora do ar, spec 0039 R7).
/// </summary>
internal sealed class FailingBillingGateway(FakeBillingGateway inner) : IBillingGateway
{
    private readonly ConcurrentDictionary<string, byte> _failingIds = new();

    public bool FailCheckout { get; set; }

    public bool FailCancel { get; set; }

    public bool FailGet { get; set; }

    public void FailGetFor(string gatewaySubscriptionId) => _failingIds[gatewaySubscriptionId] = 0;

    public async Task<string> CreateCheckoutAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (FailCheckout)
        {
            throw new BillingGatewayException("falha simulada no checkout");
        }

        return await inner.CreateCheckoutAsync(userId, cancellationToken);
    }

    public async Task CancelAtPeriodEndAsync(string gatewaySubscriptionId, CancellationToken cancellationToken)
    {
        if (FailCancel)
        {
            throw new BillingGatewayException("falha simulada no cancelamento");
        }

        await inner.CancelAtPeriodEndAsync(gatewaySubscriptionId, cancellationToken);
    }

    public async Task<GatewaySubscriptionState?> GetSubscriptionAsync(string gatewaySubscriptionId, CancellationToken cancellationToken)
    {
        if (FailGet || _failingIds.ContainsKey(gatewaySubscriptionId))
        {
            throw new BillingGatewayException("falha simulada na consulta");
        }

        return await inner.GetSubscriptionAsync(gatewaySubscriptionId, cancellationToken);
    }

    public BillingEvent? ParseWebhook(string rawBody, string? signatureHeader, DateTimeOffset now) =>
        inner.ParseWebhook(rawBody, signatureHeader, now);
}

/// <summary>Host de teste com o gateway simulado envolvido pelo <see cref="FailingBillingGateway"/> (spec 0039, fatia 1).</summary>
internal sealed class FailingBillingTestFactory : WebApplicationFactory<Program>
{
    public const string WebhookSecret = "test-webhook-secret";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("Billing:Provider", "Fake");
        builder.UseSetting("Billing:WebhookSecret", WebhookSecret);
        builder.UseSetting("Billing:PlanPriceLabel", "R$ 0,00/mês (teste)");
        builder.UseSetting("RateLimiting:SubscriptionActions:PermitLimit", "1000");
        builder.UseSetting("RateLimiting:BillingWebhook:PermitLimit", "1000");

        // ConfigureTestServices roda depois do Program: a última registração de IBillingGateway vence.
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<FailingBillingGateway>(sp => new FailingBillingGateway(sp.GetRequiredService<FakeBillingGateway>()));
            services.AddSingleton<IBillingGateway>(sp => sp.GetRequiredService<FailingBillingGateway>());
        });
    }
}

/// <summary>Falhas do gateway de cobrança (spec 0039, R7): 503 sem efeito parcial, reenvio do webhook e reconciliação tolerante.</summary>
public sealed class BillingGatewayFailureTests : IAsyncLifetime
{
    private const string Base = "/api/v1/me/subscription";
    private const string Webhook = "/api/v1/billing/webhook";
    private const string BillingUnavailableType = "https://fecha11.app/errors/billing-unavailable";
    private const string WebhookUnavailableType = "https://fecha11.app/errors/billing-gateway-unavailable";
    private static readonly DateTimeOffset OldPeriodEnd = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly List<string> _emails = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_emails.Count == 0)
        {
            return;
        }

        using var factory = new FailingBillingTestFactory();
        await Fecha11.Api.Tests.Identity.RegistrationTestCleanup.DeleteUsersAsync(factory, [.. _emails]);
    }

    private async Task<(Guid Id, string Token)> UserAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        var email = UniqueEmail("gwfail");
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

    private static Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string body, string signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Webhook) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Billing-Signature", signature);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> CompleteCheckoutAsync(HttpClient client, string token) =>
        CallAsync(client, HttpMethod.Post, "/api/v1/dev/billing/complete-checkout", token);

    private static async Task<string> GatewayIdAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
            .Where(s => s.UserId == userId).Select(s => s.GatewaySubscriptionId).SingleAsync();
    }

    private static async Task<int> SubscriptionCountAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>().CountAsync(s => s.UserId == userId);
    }

    private static async Task<bool> CancelAtPeriodEndInDbAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
            .Where(s => s.UserId == userId).Select(s => s.CancelAtPeriodEnd).SingleAsync();
    }

    [Fact]
    public async Task Checkout_returns_503_and_creates_no_subscription_when_gateway_fails()
    {
        using var factory = new FailingBillingTestFactory();
        var client = factory.CreateClient();
        var failing = factory.Services.GetRequiredService<FailingBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);

        failing.FailCheckout = true;
        var response = await CallAsync(client, HttpMethod.Post, Base + "/checkout", token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(BillingUnavailableType, problem.GetProperty("type").GetString());
        Assert.Equal(0, await SubscriptionCountAsync(factory, userId));

        var state = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("falha simulada", state);

        // Gateway voltou: o mesmo organizador consegue abrir o checkout.
        failing.FailCheckout = false;
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(client, HttpMethod.Post, Base + "/checkout", token)).StatusCode);
    }

    [Fact]
    public async Task Cancel_returns_503_and_keeps_cancel_at_period_end_false_when_cancel_call_fails()
    {
        using var factory = new FailingBillingTestFactory();
        var client = factory.CreateClient();
        var failing = factory.Services.GetRequiredService<FailingBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, token)).StatusCode);

        failing.FailCancel = true;
        var response = await CallAsync(client, HttpMethod.Post, Base + "/cancel", token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(BillingUnavailableType, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString());
        Assert.False(await CancelAtPeriodEndInDbAsync(factory, userId));

        failing.FailCancel = false;
        var stateAfter = await (await CallAsync(client, HttpMethod.Get, Base, token)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(stateAfter.GetProperty("cancelAtPeriodEnd").GetBoolean());
    }

    [Fact]
    public async Task Cancel_succeeds_and_marks_locally_when_state_lookup_fails_after_cancel()
    {
        using var factory = new FailingBillingTestFactory();
        var client = factory.CreateClient();
        var failing = factory.Services.GetRequiredService<FailingBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, token)).StatusCode);

        // O POST de cancelamento funciona; só a consulta seguinte falha.
        failing.FailGet = true;
        Assert.Equal(HttpStatusCode.NoContent, (await CallAsync(client, HttpMethod.Post, Base + "/cancel", token)).StatusCode);
        failing.FailGet = false;

        Assert.True(await CancelAtPeriodEndInDbAsync(factory, userId));
        var state = await (await CallAsync(client, HttpMethod.Get, Base, token)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(state.GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.True(state.GetProperty("entitled").GetBoolean());
    }

    [Fact]
    public async Task Webhook_returns_503_without_recording_event_and_applies_state_on_retry()
    {
        using var factory = new FailingBillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var failing = factory.Services.GetRequiredService<FailingBillingGateway>();
        var (userId, token) = await UserAsync(factory, client);
        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, token)).StatusCode);

        var subscriptionId = await GatewayIdAsync(factory, userId);
        gateway.SetState(subscriptionId, s => s with { CancelAtPeriodEnd = true });
        const string eventId = "evt_gw_fail_retry";
        var (body, signature) = gateway.CreateSignedEvent(BillingEventTypes.SubscriptionUpdated, subscriptionId, userId, eventId);

        failing.FailGet = true;
        var failed = await PostWebhookAsync(client, body, signature);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        var raw = await failed.Content.ReadAsStringAsync();
        Assert.Equal(WebhookUnavailableType, JsonDocument.Parse(raw).RootElement.GetProperty("type").GetString());
        Assert.DoesNotContain(subscriptionId, raw);
        Assert.DoesNotContain(userId.ToString(), raw);
        Assert.DoesNotContain(eventId, raw);
        Assert.DoesNotContain("fake_", raw);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(0, await db.Set<BillingWebhookEvent>().CountAsync(e => e.EventId == eventId));
        }

        // O gateway volta e reenvia o mesmo evento: agora processa e aplica o estado.
        failing.FailGet = false;
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, body, signature)).StatusCode);
        Assert.True(await CancelAtPeriodEndInDbAsync(factory, userId));

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(1, await db.Set<BillingWebhookEvent>().CountAsync(e => e.EventId == eventId));
            await db.Set<BillingWebhookEvent>().Where(e => e.EventId == eventId).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task Reconciliation_counts_the_failed_subscription_and_saves_the_others()
    {
        using var factory = new FailingBillingTestFactory();
        var client = factory.CreateClient();
        var gateway = factory.Services.GetRequiredService<FakeBillingGateway>();
        var failing = factory.Services.GetRequiredService<FailingBillingGateway>();
        var (userA, tokenA) = await UserAsync(factory, client);
        var (userB, tokenB) = await UserAsync(factory, client);
        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, tokenA)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await CompleteCheckoutAsync(client, tokenB)).StatusCode);

        var subscriptionA = await GatewayIdAsync(factory, userA);
        var subscriptionB = await GatewayIdAsync(factory, userB);

        // Ambas vencidas há muito tempo: o job ordena por fim do período e pega estas primeiro (sobras de outros testes não ficam à frente).
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
                .Where(s => s.UserId == userA || s.UserId == userB)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.CurrentPeriodEnd, OldPeriodEnd));
        }

        gateway.SetState(subscriptionA, s => s with { CurrentPeriodEnd = OldPeriodEnd });
        gateway.SetState(subscriptionB, s => s with
        {
            Status = GatewaySubscriptionStatus.Ended,
            EndedByPaymentFailure = false,
            CurrentPeriodEnd = OldPeriodEnd,
        });
        failing.FailGetFor(subscriptionA);

        ReconcileResult result;
        using (var scope = factory.Services.CreateScope())
        {
            result = await scope.ServiceProvider.GetRequiredService<SubscriptionUseCases>().ReconcileAsync(CancellationToken.None);
        }

        Assert.Equal(1, result.Changed);
        Assert.Equal(1, result.Failed);

        using var verify = factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        Assert.Equal(SubscriptionStatus.Ended, await db.Set<OrganizerSubscription>().Where(s => s.UserId == userB).Select(s => s.Status).SingleAsync());
        Assert.Equal(SubscriptionStatus.Active, await db.Set<OrganizerSubscription>().Where(s => s.UserId == userA).Select(s => s.Status).SingleAsync());
    }
}
