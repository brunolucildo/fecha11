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
using Fecha11.Modules.Subscriptions.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Captura todas as mensagens de log (todas as categorias, mensagem formatada, exceções e escopos).</summary>
internal sealed class BillingLogCapture : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Sink(this);

    public void Dispose()
    {
    }

    private sealed class Sink(BillingLogCapture owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            owner.Messages.Enqueue("[scope] " + state);
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            owner.Messages.Enqueue(formatter(state, exception));
            owner.Messages.Enqueue(state?.ToString() ?? string.Empty);
            if (exception is not null)
            {
                owner.Messages.Enqueue(exception.ToString());
            }
        }
    }
}

/// <summary>
/// Stripe falso para o host: responde o checkout (<c>POST v1/checkout/sessions</c>) e a consulta da assinatura
/// (<c>GET v1/subscriptions/{id}</c>). Os códigos são mutáveis por teste; nunca toca na rede.
/// </summary>
internal sealed class StripeHostFake
{
    public const string CheckoutUrl = "https://checkout.stripe.com/c/pay/cs_test_1";

    private const string SubscriptionTemplate =
        "{\"id\":\"{ID}\",\"object\":\"subscription\",\"status\":\"active\",\"cancel_at_period_end\":false,\"customer\":\"{CUS}\",\"items\":{\"object\":\"list\",\"data\":[{\"id\":\"si_host_1\",\"object\":\"subscription_item\",\"current_period_end\":{END}}]}}";

    private const string LeakyError =
        "{\"error\":{\"message\":\"No such subscription: 'sub_leak' for customer cus_leak, checkout cs_test_leak, key sk_test_leak, secret whsec_leak\",\"type\":\"api_error\",\"code\":\"temporarily_unavailable\"}}";

    public StripeHostFake()
    {
        Handler = new StripeStubHandler((request, _) => Task.FromResult(Route(request)));
    }

    public StripeStubHandler Handler { get; }

    public int CheckoutStatus { get; set; } = 200;

    public int GetStatus { get; set; } = 200;

    public string CustomerId { get; } = "cus_" + Guid.NewGuid().ToString("N");

    public IEnumerable<CapturedRequest> Gets => Handler.Requests.Where(r => r.Method == HttpMethod.Get);

    public IEnumerable<CapturedRequest> Checkouts => Handler.Requests.Where(r => r.Method == HttpMethod.Post);

    public static string NewSubscriptionId() => "sub_" + Guid.NewGuid().ToString("N");

    private HttpResponseMessage Route(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Post && path == "/v1/checkout/sessions")
        {
            return CheckoutStatus == 200
                ? StripeHarness.Json(200, "{\"id\":\"cs_test_1\",\"object\":\"checkout.session\",\"url\":\"" + CheckoutUrl + "\"}")
                : StripeHarness.Json(CheckoutStatus, LeakyError);
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/v1/subscriptions/", StringComparison.Ordinal))
        {
            if (GetStatus != 200)
            {
                return StripeHarness.Json(GetStatus, LeakyError);
            }

            var id = path["/v1/subscriptions/".Length..];
            var periodEnd = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
            var json = SubscriptionTemplate.Replace("{ID}", id).Replace("{CUS}", CustomerId).Replace("{END}", periodEnd.ToString());
            return StripeHarness.Json(200, json);
        }

        return StripeHarness.Json(404, "{}");
    }
}

/// <summary>Host de integração com <c>Billing:Provider=Stripe</c>, Postgres real e o Stripe falso no HttpClient tipado.</summary>
internal sealed class StripeHostTestFactory(StripeHostFake fake, BillingLogCapture? logs = null) : WebApplicationFactory<Program>
{
    public const string SecretKey = "sk_test_host-chave-de-teste";
    public const string PriceId = "price_host_teste";
    public const string WebhookSecret = "whsec_host_teste_123";
    public const string PlanPriceLabel = "R$ 19,90/mês";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("STRIPE_SECRET_KEY", SecretKey);
        builder.UseSetting("Billing:Provider", "Stripe");
        builder.UseSetting("Billing:StripePriceId", PriceId);
        builder.UseSetting("Billing:WebhookSecret", WebhookSecret);
        builder.UseSetting("Billing:PlanPriceLabel", PlanPriceLabel);
        builder.UseSetting("RateLimiting:SubscriptionActions:PermitLimit", "1000");
        builder.UseSetting("RateLimiting:BillingWebhook:PermitLimit", "1000");

        if (logs is not null)
        {
            builder.ConfigureLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddProvider(logs);
            });
        }

        // ConfigureTestServices roda depois do Program: o último ConfigurePrimaryHttpMessageHandler vence.
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient<IBillingGateway, StripeBillingGateway>()
                .ConfigurePrimaryHttpMessageHandler(() => fake.Handler);
        });
    }
}

/// <summary>Cobrança com Stripe no host (spec 0039, fatia 3): assinatura do webhook, falhas, limite de corpo, logs e R11.</summary>
public sealed class StripeBillingHostTests : IAsyncLifetime
{
    private const string Base = "/api/v1/me/subscription";
    private const string Webhook = "/api/v1/billing/webhook";
    private const string Checkout = "/api/v1/me/subscription/checkout";
    private const string Signature = "Stripe-Signature";
    private const string Legacy = "X-Billing-Signature";
    private const string BillingUnavailableType = "https://fecha11.app/errors/billing-unavailable";
    private const string GatewayUnavailableType = "https://fecha11.app/errors/billing-gateway-unavailable";
    private const string InvalidSignatureType = "https://fecha11.app/errors/invalid-signature";
    private readonly List<string> _emails = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (_emails.Count == 0)
        {
            return;
        }

        using var factory = new StripeHostTestFactory(new StripeHostFake());
        await Fecha11.Api.Tests.Identity.RegistrationTestCleanup.DeleteUsersAsync(factory, [.. _emails]);
    }

    private async Task<(Guid Id, string Token)> UserAsync(WebApplicationFactory<Program> factory, HttpClient client)
    {
        var email = UniqueEmail("stripehost");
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

    private static Task<HttpResponseMessage> PostWebhookAsync(HttpClient client, string body, string headerName, string headerValue)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Webhook) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(headerName, headerValue);
        return client.SendAsync(request);
    }

    /// <summary>Cabeçalho com dois <c>v1</c> (o primeiro inválido, o segundo válido) e um <c>v0</c>, como o Stripe envia na rotação.</summary>
    private static string TwoV1Header(string validHeader)
    {
        var parts = validHeader.Split(',');
        var timestamp = parts[0];
        var validV1 = parts[1];
        return $"{timestamp},v1={new string('0', 64)},v0=abcdef0123,{validV1}";
    }

    private static string CheckoutEvent(string eventId, string sessionId, Guid userId, string subscriptionId, string customerId) =>
        "{\"id\":\"" + eventId + "\",\"object\":\"event\",\"api_version\":\"" + "2026-12-16.endive" + "\",\"type\":\"checkout.session.completed\","
        + "\"data\":{\"object\":{\"id\":\"" + sessionId + "\",\"object\":\"checkout.session\",\"mode\":\"subscription\","
        + "\"client_reference_id\":\"" + userId.ToString("D") + "\",\"customer\":\"" + customerId + "\",\"subscription\":\"" + subscriptionId + "\"}}}";

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<int> BillingEventCountAsync(WebApplicationFactory<Program> factory, string eventId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<BillingWebhookEvent>()
            .CountAsync(e => e.EventId == eventId);
    }

    private static async Task<int> SubscriptionCountAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
            .CountAsync(s => s.UserId == userId);
    }

    private static async Task<string> GatewayIdAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>().Set<OrganizerSubscription>()
            .Where(s => s.UserId == userId).Select(s => s.GatewaySubscriptionId).SingleAsync();
    }

    [Fact]
    public async Task Webhook_with_a_timestamp_out_of_the_unix_range_is_rejected_as_invalid_signature_not_500()
    {
        using var factory = new StripeHostTestFactory(new StripeHostFake());
        using var client = factory.CreateClient();

        var response = await PostWebhookAsync(client, "{}", Signature, "t=99999999999999,v1=00");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(InvalidSignatureType, (await ReadJsonAsync(response)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Webhook_with_two_v1_signatures_applies_the_subscription_when_the_second_is_valid()
    {
        var fake = new StripeHostFake();
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();
        var (userId, token) = await UserAsync(factory, client);

        var subscriptionId = StripeHostFake.NewSubscriptionId();
        var eventId = "evt_host_" + Guid.NewGuid().ToString("N");
        var body = CheckoutEvent(eventId, "cs_test_" + Guid.NewGuid().ToString("N"), userId, subscriptionId, fake.CustomerId);
        var valid = StripeHarness.Sign(body, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);
        var header = TwoV1Header(valid);

        var response = await PostWebhookAsync(client, body, Signature, header);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await BillingEventCountAsync(factory, eventId));
        Assert.Equal(subscriptionId, await GatewayIdAsync(factory, userId));

        // R1/R11: o organizador passa a ter direito, e a tela recebe o texto de preço configurado.
        var state = await ReadJsonAsync(await CallAsync(client, HttpMethod.Get, Base, token));
        Assert.Equal("active", state.GetProperty("status").GetString());
        Assert.True(state.GetProperty("entitled").GetBoolean());
        Assert.Equal(StripeHostTestFactory.PlanPriceLabel, state.GetProperty("planPriceLabel").GetString());
        Assert.Contains(fake.Gets, r => r.Uri.AbsolutePath == "/v1/subscriptions/" + subscriptionId);
    }

    [Fact]
    public async Task Same_body_sent_in_the_legacy_header_is_rejected_on_stripe()
    {
        var fake = new StripeHostFake();
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();
        var (userId, _) = await UserAsync(factory, client);

        var subscriptionId = StripeHostFake.NewSubscriptionId();
        var eventId = "evt_host_" + Guid.NewGuid().ToString("N");
        var body = CheckoutEvent(eventId, "cs_test_" + Guid.NewGuid().ToString("N"), userId, subscriptionId, fake.CustomerId);
        var valid = StripeHarness.Sign(body, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);

        var response = await PostWebhookAsync(client, body, Legacy, valid);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(InvalidSignatureType, (await ReadJsonAsync(response)).GetProperty("type").GetString());
        Assert.Equal(0, await BillingEventCountAsync(factory, eventId));
        Assert.Equal(0, await SubscriptionCountAsync(factory, userId));
        Assert.Empty(fake.Gets);
    }

    [Fact]
    public async Task Webhook_returns_503_without_recording_event_and_applies_it_on_resend()
    {
        var fake = new StripeHostFake();
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();
        var (userId, token) = await UserAsync(factory, client);

        var subscriptionId = StripeHostFake.NewSubscriptionId();
        var eventId = "evt_host_" + Guid.NewGuid().ToString("N");
        var body = CheckoutEvent(eventId, "cs_test_" + Guid.NewGuid().ToString("N"), userId, subscriptionId, fake.CustomerId);
        var signed = StripeHarness.Sign(body, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);

        fake.GetStatus = 503;
        var failed = await PostWebhookAsync(client, body, Signature, signed);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(GatewayUnavailableType, (await ReadJsonAsync(failed)).GetProperty("type").GetString());
        Assert.Equal(0, await BillingEventCountAsync(factory, eventId));
        Assert.Equal(0, await SubscriptionCountAsync(factory, userId));

        // Gateway voltou: o mesmo evento reenviado é processado e aplica o efeito.
        fake.GetStatus = 200;
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, body, Signature, signed)).StatusCode);
        Assert.Equal(1, await BillingEventCountAsync(factory, eventId));
        Assert.True((await ReadJsonAsync(await CallAsync(client, HttpMethod.Get, Base, token))).GetProperty("entitled").GetBoolean());
    }

    [Fact]
    public async Task Webhook_body_over_64_kb_returns_413()
    {
        var fake = new StripeHostFake();
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();

        var body = "{\"id\":\"evt_big\",\"pad\":\"" + new string('a', 65 * 1024) + "\"}";
        var signed = StripeHarness.Sign(body, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);

        var response = await PostWebhookAsync(client, body, Signature, signed);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(fake.Gets);
    }

    [Fact]
    public async Task Checkout_sends_bearer_key_stripe_version_and_form_without_email_and_returns_the_stub_url()
    {
        var fake = new StripeHostFake();
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();
        var (userId, token) = await UserAsync(factory, client);

        var response = await CallAsync(client, HttpMethod.Post, Checkout, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(StripeHostFake.CheckoutUrl, (await ReadJsonAsync(response)).GetProperty("checkoutUrl").GetString());

        var sent = Assert.Single(fake.Checkouts);
        Assert.Equal("/v1/checkout/sessions", sent.Uri.AbsolutePath);
        Assert.Equal("Bearer " + StripeHostTestFactory.SecretKey, sent.Headers["Authorization"]);
        Assert.Equal(StripeBillingGateway.StripeApiVersion, sent.Headers["Stripe-Version"]);

        var form = StripeHarness.ParseForm(sent.Body);
        Assert.Equal(StripeHostTestFactory.PriceId, form["line_items[0][price]"]);
        Assert.Equal(userId.ToString("D"), form["client_reference_id"]);
        Assert.DoesNotContain(form.Keys, k => k.Contains("email", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("@", sent.Body);
        Assert.DoesNotContain("%40", sent.Body);
    }

    [Fact]
    public async Task Checkout_returns_503_when_stripe_fails()
    {
        var fake = new StripeHostFake { CheckoutStatus = 503 };
        using var factory = new StripeHostTestFactory(fake);
        using var client = factory.CreateClient();
        var (_, token) = await UserAsync(factory, client);

        var response = await CallAsync(client, HttpMethod.Post, Checkout, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(BillingUnavailableType, (await ReadJsonAsync(response)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Logs_never_contain_stripe_ids_keys_secrets_or_the_raw_webhook_body()
    {
        var fake = new StripeHostFake();
        var logs = new BillingLogCapture();
        using var factory = new StripeHostTestFactory(fake, logs);
        using var client = factory.CreateClient();
        var (userId, token) = await UserAsync(factory, client);

        // Checkout com sucesso, webhook com sucesso e uma falha 500 do Stripe no caminho do webhook.
        Assert.Equal(HttpStatusCode.OK, (await CallAsync(client, HttpMethod.Post, Checkout, token)).StatusCode);

        var subscriptionId = StripeHostFake.NewSubscriptionId();
        var okBody = CheckoutEvent("evt_host_" + Guid.NewGuid().ToString("N"), "cs_test_" + Guid.NewGuid().ToString("N"), userId, subscriptionId, fake.CustomerId);
        var okSigned = StripeHarness.Sign(okBody, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(client, okBody, Signature, okSigned)).StatusCode);

        fake.GetStatus = 500;
        var failBody = CheckoutEvent("evt_host_" + Guid.NewGuid().ToString("N"), "cs_test_" + Guid.NewGuid().ToString("N"), userId, StripeHostFake.NewSubscriptionId(), fake.CustomerId);
        var failSigned = StripeHarness.Sign(failBody, DateTimeOffset.UtcNow, StripeHostTestFactory.WebhookSecret);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostWebhookAsync(client, failBody, Signature, failSigned)).StatusCode);

        var captured = logs.Messages.ToArray();
        // Sanidade: a captura funcionou e o log de rejeição do gateway foi visto.
        Assert.Contains(captured, m => m.Contains("Stripe recusou a chamada", StringComparison.Ordinal));

        var forbidden = new[] { "sk_test_", "sk_", "rk_", "whsec_", "sub_", "cus_", "cs_", okBody, failBody, StripeHostTestFactory.SecretKey, StripeHostTestFactory.WebhookSecret, subscriptionId };
        foreach (var message in captured)
        {
            foreach (var fragment in forbidden)
            {
                Assert.False(message.Contains(fragment, StringComparison.Ordinal), $"log contém '{fragment}': {message}");
            }
        }
    }
}
