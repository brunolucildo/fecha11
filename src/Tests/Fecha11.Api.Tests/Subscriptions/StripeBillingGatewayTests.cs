using System.Net;
using System.Text;
using System.Text.Json;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Requisição capturada pelo <see cref="StripeStubHandler"/>.</summary>
internal sealed record CapturedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>Handler HTTP falso: grava cada requisição e devolve a resposta programada. Nunca toca na rede.</summary>
internal sealed class StripeStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    public List<CapturedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(
            h => h.Key,
            h => string.Join(",", h.Value),
            StringComparer.OrdinalIgnoreCase);
        Requests.Add(new CapturedRequest(request.Method, request.RequestUri!, headers, body));

        return await respond(request, cancellationToken);
    }
}

/// <summary>Logger de captura: guarda a mensagem formatada e a do erro, se houver.</summary>
internal sealed class CapturingLogger : ILogger<StripeBillingGateway>
{
    public List<string> Messages { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
        if (exception is not null)
        {
            Messages.Add(exception.ToString());
        }
    }
}

internal static class StripeHarness
{
    public const string WebhookSecret = "whsec_test_secret";

    public static readonly StripeGatewayOptions Options = new()
    {
        PriceId = "price_test123",
        WebhookSecret = WebhookSecret,
        FrontendBaseUrl = "https://app.fecha11.test",
    };

    public static StripeBillingGateway Create(StripeStubHandler handler, ILogger<StripeBillingGateway>? logger = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://api.stripe.com/") }, Options, logger);

    public static StripeStubHandler Respond(int status, string json) =>
        new((_, _) => Task.FromResult(Json(status, json)));

    public static HttpResponseMessage Json(int status, string json) =>
        new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Decodifica um corpo <c>application/x-www-form-urlencoded</c> (uma chave por posição).</summary>
    public static Dictionary<string, string> ParseForm(string body)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : string.Empty;
            result[key] = value;
        }

        return result;
    }

    /// <summary>Cabeçalho <c>Stripe-Signature</c> válido para o corpo, no instante dado.</summary>
    public static string Sign(string body, DateTimeOffset at, string secret = WebhookSecret) =>
        WebhookSignature.Sign(secret, at, body);
}

public sealed class StripeBillingGatewayTests
{
    private const string CheckoutUrl = "https://checkout.stripe.com/c/pay/cs_test_x";
    private const string CheckoutBody = """{"id":"cs_test_x","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_x"}""";
    private const string PeriodEnd = "1767225600"; // 2026-01-01T00:00:00Z

    private const string SubscriptionId = "sub_abc123";
    private const string CustomerId = "cus_abc123";

    private static readonly string[] ForbiddenInMessages =
    [
        "sub_", "cus_", "cs_", "sk_", "whsec_", "No such subscription", "cs_test_abc", "sk_test_abc123",
    ];

    private const string LeakyErrorBody = """
        {"error":{"message":"No such subscription: 'sub_abc123' for customer cus_abc123, checkout cs_test_abc, key sk_test_abc123, secret whsec_test_secret","type":"invalid_request_error","code":"resource_missing"}}
        """;

    private static string SubscriptionJson(string status, string extra = "") => $$"""
        {"id":"sub_abc123","object":"subscription","status":"{{status}}","cancel_at_period_end":false,"customer":"cus_abc123","items":{"object":"list","data":[{"id":"si_1","object":"subscription_item","current_period_end":{{PeriodEnd}}}]}{{extra}}}
        """;

    // ---------------------------------------------------------------- Checkout

    [Fact]
    public async Task Checkout_form_carries_subscription_price_and_user_references()
    {
        var handler = StripeHarness.Respond(200, CheckoutBody);
        var gateway = StripeHarness.Create(handler);
        var userId = Guid.NewGuid();

        await gateway.CreateCheckoutAsync(userId, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.stripe.com/v1/checkout/sessions", request.Uri.ToString());

        var form = StripeHarness.ParseForm(request.Body);
        Assert.Equal("subscription", form["mode"]);
        Assert.Equal("price_test123", form["line_items[0][price]"]);
        Assert.Equal("1", form["line_items[0][quantity]"]);
        Assert.Equal("card", form["allowed_payment_method_types[0]"]);
        Assert.False(form.ContainsKey("payment_method_types[0]"));
        Assert.Equal(userId.ToString("D"), form["client_reference_id"]);
        Assert.Equal(userId.ToString("D"), form["subscription_data[metadata][user_id]"]);
        Assert.Equal("pt-BR", form["locale"]);
        Assert.Equal("https://app.fecha11.test/assinatura?checkout=sucesso", form["success_url"]);
        Assert.Equal("https://app.fecha11.test/assinatura?checkout=cancelado", form["cancel_url"]);
    }

    [Fact]
    public async Task Checkout_form_does_not_send_personal_data_or_match_text()
    {
        var handler = StripeHarness.Respond(200, CheckoutBody);
        var gateway = StripeHarness.Create(handler);

        await gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        var form = StripeHarness.ParseForm(request.Body);
        Assert.DoesNotContain(form.Keys, key => key.Contains("email", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(form.Keys, key => key.Contains("name", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(form.Keys, key => key.Contains("phone", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("partida", request.Body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Checkout_sends_stripe_version_and_a_fresh_idempotency_key_per_call()
    {
        var handler = StripeHarness.Respond(200, CheckoutBody);
        var gateway = StripeHarness.Create(handler);
        var userId = Guid.NewGuid();

        await gateway.CreateCheckoutAsync(userId, CancellationToken.None);
        await gateway.CreateCheckoutAsync(userId, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        foreach (var request in handler.Requests)
        {
            Assert.Equal(StripeBillingGateway.StripeApiVersion, request.Headers["Stripe-Version"]);
            Assert.False(string.IsNullOrWhiteSpace(request.Headers["Idempotency-Key"]));
        }

        Assert.NotEqual(handler.Requests[0].Headers["Idempotency-Key"], handler.Requests[1].Headers["Idempotency-Key"]);
    }

    [Fact]
    public async Task Checkout_returns_the_stripe_checkout_url()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, CheckoutBody));

        var url = await gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(CheckoutUrl, url);
    }

    [Theory]
    [InlineData("http://checkout.stripe.com/x")]
    [InlineData("https://checkout.stripe.com.evil.com/x")]
    [InlineData("https://evil.com/checkout.stripe.com")]
    [InlineData("https://user:pw@checkout.stripe.com/x")]
    [InlineData("/x")]
    public async Task Checkout_rejects_urls_outside_stripe_https_host(string url)
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, JsonSerializer.Serialize(new { id = "cs_test_x", url })));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Checkout_rejects_response_without_url()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, """{"id":"cs_test_x","object":"checkout.session"}"""));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None));
    }

    // ---------------------------------------------------------------- Cancel

    [Fact]
    public async Task Cancel_posts_cancel_at_period_end_with_idempotency_key()
    {
        var handler = StripeHarness.Respond(200, "{}");
        var gateway = StripeHarness.Create(handler);

        await gateway.CancelAtPeriodEndAsync(SubscriptionId, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.stripe.com/v1/subscriptions/sub_abc123", request.Uri.ToString());
        Assert.Equal("true", StripeHarness.ParseForm(request.Body)["cancel_at_period_end"]);
        Assert.False(string.IsNullOrWhiteSpace(request.Headers["Idempotency-Key"]));
        Assert.Equal(StripeBillingGateway.StripeApiVersion, request.Headers["Stripe-Version"]);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("sub_")]
    [InlineData("sub_a/../b")]
    [InlineData("sub_a?x=1")]
    public async Task Cancel_with_malformed_id_throws_and_sends_no_request(string id)
    {
        var handler = StripeHarness.Respond(200, "{}");
        var gateway = StripeHarness.Create(handler);

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CancelAtPeriodEndAsync(id, CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("sub_")]
    [InlineData("sub_a/../b")]
    [InlineData("sub_a?x=1")]
    public async Task Get_with_malformed_id_throws_and_sends_no_request(string id)
    {
        var handler = StripeHarness.Respond(200, "{}");
        var gateway = StripeHarness.Create(handler);

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(id, CancellationToken.None));

        Assert.Empty(handler.Requests);
    }

    // ---------------------------------------------------------------- Get state

    [Theory]
    [InlineData("active", GatewaySubscriptionStatus.Active)]
    [InlineData("trialing", GatewaySubscriptionStatus.Active)]
    [InlineData("past_due", GatewaySubscriptionStatus.PastDue)]
    [InlineData("canceled", GatewaySubscriptionStatus.Ended)]
    [InlineData("unpaid", GatewaySubscriptionStatus.Ended)]
    [InlineData("incomplete", GatewaySubscriptionStatus.Ended)]
    [InlineData("incomplete_expired", GatewaySubscriptionStatus.Ended)]
    [InlineData("paused", GatewaySubscriptionStatus.Ended)]
    [InlineData("algo_novo", GatewaySubscriptionStatus.Ended)]
    public async Task Get_maps_stripe_status_fail_closed(string stripeStatus, GatewaySubscriptionStatus expected)
    {
        var handler = StripeHarness.Respond(200, SubscriptionJson(stripeStatus));
        var gateway = StripeHarness.Create(handler);

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.NotNull(state);
        Assert.Equal(expected, state.Status);
        Assert.Equal(SubscriptionId, state.GatewaySubscriptionId);
        Assert.Equal(CustomerId, state.GatewayCustomerId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1767225600), state.CurrentPeriodEnd);
        Assert.False(state.CancelAtPeriodEnd);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal("https://api.stripe.com/v1/subscriptions/sub_abc123", handler.Requests[0].Uri.ToString());
        Assert.Equal(StripeBillingGateway.StripeApiVersion, handler.Requests[0].Headers["Stripe-Version"]);
    }

    [Fact]
    public async Task Get_reads_cancel_at_period_end_flag()
    {
        var json = SubscriptionJson("active").Replace("\"cancel_at_period_end\":false", "\"cancel_at_period_end\":true", StringComparison.Ordinal);
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.True(state!.CancelAtPeriodEnd);
    }

    [Theory]
    [InlineData("payment_failed", true)]
    [InlineData("cancellation_requested", false)]
    public async Task Canceled_by_payment_failure_is_flagged_only_for_payment_failed_reason(string reason, bool expected)
    {
        var extra = ",\"cancellation_details\":{\"reason\":\"" + reason + "\"}";
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, SubscriptionJson("canceled", extra)));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Equal(expected, state!.EndedByPaymentFailure);
    }

    [Fact]
    public async Task Customer_as_object_is_accepted()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"active","cancel_at_period_end":false,
             "customer":{"id":"cus_abc123","object":"customer"},
             "items":{"object":"list","data":[{"id":"si_1","current_period_end":1767225600}]}}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Equal("cus_abc123", state!.GatewayCustomerId);
    }

    [Fact]
    public async Task Multiple_items_use_the_latest_current_period_end()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"active","cancel_at_period_end":false,"customer":"cus_abc123",
             "items":{"object":"list","data":[
               {"id":"si_1","current_period_end":1764547200},
               {"id":"si_2","current_period_end":1767225600},
               {"id":"si_3","current_period_end":1765152000}]}}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1767225600), state!.CurrentPeriodEnd);
    }

    [Fact]
    public async Task Active_without_any_period_date_throws()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"active","cancel_at_period_end":false,"customer":"cus_abc123"}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));
    }

    [Fact]
    public async Task Canceled_without_items_period_uses_ended_at()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"canceled","cancel_at_period_end":false,"customer":"cus_abc123",
             "ended_at":1767225600,"canceled_at":1764547200}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1767225600), state!.CurrentPeriodEnd);
    }

    [Fact]
    public async Task Canceled_without_items_period_and_ended_at_uses_canceled_at()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"canceled","cancel_at_period_end":false,"customer":"cus_abc123",
             "canceled_at":1764547200}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1764547200), state!.CurrentPeriodEnd);
    }

    [Fact]
    public async Task Canceled_without_any_date_throws()
    {
        const string json = """
            {"id":"sub_abc123","object":"subscription","status":"canceled","cancel_at_period_end":false,"customer":"cus_abc123"}
            """;
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, json));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));
    }

    [Fact]
    public async Task Get_returns_null_on_404()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(404, """{"error":{"type":"invalid_request_error","code":"resource_missing"}}"""));

        var state = await gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None);

        Assert.Null(state);
    }

    [Fact]
    public async Task Cancel_404_is_an_error_not_a_silent_success()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(404, """{"error":{"type":"invalid_request_error","code":"resource_missing"}}"""));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CancelAtPeriodEndAsync(SubscriptionId, CancellationToken.None));
    }

    // ---------------------------------------------------------------- Errors (R7)

    public static TheoryData<int, bool> ErrorCases()
    {
        var data = new TheoryData<int, bool>();
        foreach (var status in new[] { 400, 401, 403, 429, 500, 503 })
        {
            data.Add(status, false); // GET
            data.Add(status, true);  // POST
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public async Task Http_error_becomes_generic_billing_gateway_exception(int status, bool post)
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(status, LeakyErrorBody));

        var ex = post
            ? await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CancelAtPeriodEndAsync(SubscriptionId, CancellationToken.None))
            : await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));

        Assert.Equal("Falha ao comunicar com o gateway de cobrança.", ex.Message);
        AssertNoLeak(ex);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("\"texto\"")]
    public async Task Unparseable_or_unexpected_shape_body_throws_billing_exception_on_get(string body)
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, body));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("\"texto\"")]
    public async Task Unparseable_or_unexpected_shape_body_throws_billing_exception_on_checkout(string body)
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, body));

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Handler_http_request_exception_becomes_billing_gateway_exception()
    {
        var handler = new StripeStubHandler((_, _) => throw new HttpRequestException("simulado"));
        var gateway = StripeHarness.Create(handler);

        var ex = await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));

        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    [Fact]
    public async Task Caller_cancellation_before_send_propagates_as_cancellation()
    {
        var handler = new StripeStubHandler(async (_, ct) =>
        {
            await Task.Delay(-1, ct);
            return StripeHarness.Json(200, "{}");
        });
        var gateway = StripeHarness.Create(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gateway.GetSubscriptionAsync(SubscriptionId, cts.Token));

        Assert.IsNotType<BillingGatewayException>(ex);
    }

    [Fact]
    public async Task Caller_cancellation_in_flight_propagates_as_cancellation()
    {
        var started = new TaskCompletionSource();
        var handler = new StripeStubHandler(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(-1, ct);
            return StripeHarness.Json(200, "{}");
        });
        var gateway = StripeHarness.Create(handler);
        using var cts = new CancellationTokenSource();

        var call = gateway.GetSubscriptionAsync(SubscriptionId, cts.Token);
        await started.Task;
        cts.Cancel();

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.IsNotType<BillingGatewayException>(ex);
    }

    [Fact]
    public async Task Timeout_like_cancellation_without_caller_token_becomes_billing_gateway_exception()
    {
        var handler = new StripeStubHandler((_, _) => throw new TaskCanceledException("simulado"));
        var gateway = StripeHarness.Create(handler);

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));
    }

    // ---------------------------------------------------------------- Logs (R7)

    [Theory]
    [InlineData(500)]
    [InlineData(429)]
    [InlineData(503)]
    public async Task Logs_record_http_status_but_never_ids_keys_or_body(int status)
    {
        var logger = new CapturingLogger();
        var gateway = StripeHarness.Create(StripeHarness.Respond(status, LeakyErrorBody), logger);

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.GetSubscriptionAsync(SubscriptionId, CancellationToken.None));

        Assert.NotEmpty(logger.Messages);
        Assert.Contains(logger.Messages, message => message.Contains(status.ToString(), StringComparison.Ordinal));
        foreach (var message in logger.Messages)
        {
            AssertNoForbidden(message);
        }
    }

    [Fact]
    public async Task Logs_contain_no_ids_when_checkout_fails()
    {
        var logger = new CapturingLogger();
        var gateway = StripeHarness.Create(StripeHarness.Respond(400, LeakyErrorBody), logger);

        await Assert.ThrowsAsync<BillingGatewayException>(() => gateway.CreateCheckoutAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Contains(logger.Messages, message => message.Contains("400", StringComparison.Ordinal));
        foreach (var message in logger.Messages)
        {
            AssertNoForbidden(message);
        }
    }

    private static void AssertNoLeak(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            AssertNoForbidden(current.Message);
        }
    }

    private static void AssertNoForbidden(string text)
    {
        foreach (var forbidden in ForbiddenInMessages)
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    // ---------------------------------------------------------------- Webhook (ParseWebhook)

    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private const string SubscriptionUpdatedEvent =
        """{"id":"evt_1Upd","object":"event","type":"customer.subscription.updated","data":{"object":{"id":"sub_abc123","object":"subscription","status":"active"}}}""";

    [Fact]
    public void ParseWebhook_valid_signature_returns_event()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var header = StripeHarness.Sign(SubscriptionUpdatedEvent, Now);

        var evt = gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionUpdated, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
    }

    [Fact]
    public void ParseWebhook_two_v1_where_only_the_second_is_correct_returns_event()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var valid = StripeHarness.Sign(SubscriptionUpdatedEvent, Now);
        var validSignature = valid.Split(",v1=")[1];
        var header = $"t={Now.ToUnixTimeSeconds()},v1={new string('0', 64)},v1={validSignature}";

        var evt = gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now);

        Assert.NotNull(evt);
    }

    [Fact]
    public void ParseWebhook_two_v1_both_wrong_returns_null()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var header = $"t={Now.ToUnixTimeSeconds()},v1={new string('0', 64)},v1={new string('f', 64)}";

        Assert.Null(gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now));
    }

    [Fact]
    public void ParseWebhook_signed_with_another_secret_returns_null()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var header = StripeHarness.Sign(SubscriptionUpdatedEvent, Now, "whsec_outro");

        Assert.Null(gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now));
    }

    [Fact]
    public void ParseWebhook_expired_timestamp_returns_null()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var header = StripeHarness.Sign(SubscriptionUpdatedEvent, Now.AddMinutes(-10));

        Assert.Null(gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now));
    }

    [Fact]
    public void ParseWebhook_future_timestamp_beyond_tolerance_returns_null()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        var header = StripeHarness.Sign(SubscriptionUpdatedEvent, Now.AddMinutes(10));

        Assert.Null(gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ParseWebhook_missing_signature_returns_null(string? header)
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));

        Assert.Null(gateway.ParseWebhook(SubscriptionUpdatedEvent, header, Now));
    }

    [Fact]
    public void ParseWebhook_valid_signature_over_unreadable_json_returns_null()
    {
        var gateway = StripeHarness.Create(StripeHarness.Respond(200, "{}"));
        const string body = "{ isto nao e json";
        var header = StripeHarness.Sign(body, Now);

        Assert.Null(gateway.ParseWebhook(body, header, Now));
    }

}
