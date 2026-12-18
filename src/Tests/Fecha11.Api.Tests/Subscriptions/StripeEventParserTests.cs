using System.Text;
using System.Text.Json;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>Testes do tradutor de eventos do webhook (<see cref="StripeEventParser"/>), sem assinatura: só o JSON.</summary>
public sealed class StripeEventParserTests
{
    private const string UserGuid = "7d6f1c2e-3b4a-4c5d-8e9f-0a1b2c3d4e5f";

    private static BillingEvent? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return StripeEventParser.Parse(document.RootElement);
    }

    private const string CheckoutSubscriptionTemplate = """
        {"id":"evt_1NxCheckout","object":"event","api_version":"2026-12-16.endive","type":"checkout.session.completed","data":{"object":{"id":"cs_test_x","object":"checkout.session","mode":"subscription","client_reference_id":"REFERENCE","subscription":"sub_abc123","customer":"cus_abc123","status":"complete"}}}
        """;

    private static string CheckoutSubscription(string reference = UserGuid) =>
        CheckoutSubscriptionTemplate.Replace("REFERENCE", reference, StringComparison.Ordinal);

    private const string CheckoutPayment = """
        {"id":"evt_1NxPayment","object":"event","api_version":"2026-12-16.endive","type":"checkout.session.completed","data":{"object":{"id":"cs_test_p","object":"checkout.session","mode":"payment","client_reference_id":"7d6f1c2e-3b4a-4c5d-8e9f-0a1b2c3d4e5f","subscription":null,"customer":"cus_abc123","status":"complete"}}}
        """;

    private const string SubscriptionUpdated = """
        {"id":"evt_1Upd","object":"event","api_version":"2026-12-16.endive","type":"customer.subscription.updated","data":{"object":{"id":"sub_abc123","object":"subscription","status":"past_due","customer":"cus_abc123"}}}
        """;

    private const string SubscriptionDeleted = """
        {"id":"evt_1Del","object":"event","api_version":"2026-12-16.endive","type":"customer.subscription.deleted","data":{"object":{"id":"sub_abc123","object":"subscription","status":"canceled","customer":"cus_abc123"}}}
        """;

    private const string InvoiceFailedNested = """
        {"id":"evt_1Inv","object":"event","api_version":"2026-12-16.endive","type":"invoice.payment_failed","data":{"object":{"id":"in_1Abc","object":"invoice","customer":"cus_abc123","parent":{"type":"subscription_details","subscription_details":{"subscription":"sub_abc123"}}}}}
        """;

    private const string InvoiceFailedLegacy = """
        {"id":"evt_1InvOld","object":"event","type":"invoice.payment_failed","data":{"object":{"id":"in_1Old","object":"invoice","customer":"cus_abc123","subscription":"sub_abc123"}}}
        """;

    private const string InvoiceAvulsa = """
        {"id":"evt_1InvAv","object":"event","api_version":"2026-12-16.endive","type":"invoice.payment_failed","data":{"object":{"id":"in_1Av","object":"invoice","customer":"cus_abc123","parent":null,"subscription":null}}}
        """;

    private const string ChargeSucceeded = """
        {"id":"evt_1Chg","object":"event","api_version":"2026-12-16.endive","type":"charge.succeeded","data":{"object":{"id":"ch_1Abc","object":"charge","amount":2990}}}
        """;

    private static string SubscriptionUpdatedWithId(string id) =>
        """{"id":"evt_1Bad","object":"event","type":"customer.subscription.updated","data":{"object":{"id":"ID","object":"subscription"}}}""".Replace("ID", id, StringComparison.Ordinal);

    // ---------------------------------------------------------------- checkout

    [Fact]
    public void Checkout_in_subscription_mode_returns_subscription_and_user()
    {
        var evt = Parse(CheckoutSubscription());

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.CheckoutCompleted, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
        Assert.Equal(Guid.Parse(UserGuid), evt.UserId);
    }

    [Fact]
    public void Checkout_with_non_guid_client_reference_has_null_user_but_is_still_an_event()
    {
        var evt = Parse(CheckoutSubscription(reference: "nao-e-guid"));

        Assert.NotNull(evt);
        Assert.Null(evt.UserId);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
    }

    [Fact]
    public void Checkout_in_payment_mode_has_null_ids()
    {
        var evt = Parse(CheckoutPayment);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.CheckoutCompleted, evt.Type);
        Assert.Null(evt.GatewaySubscriptionId);
        Assert.Null(evt.UserId);
    }

    [Theory]
    [InlineData("sub_a b")]
    [InlineData("abc")]
    public void Checkout_with_malformed_subscription_id_has_null_subscription_id(string id)
    {
        var json = CheckoutSubscription().Replace("\"subscription\":\"sub_abc123\"", $"\"subscription\":\"{id}\"", StringComparison.Ordinal);

        var evt = Parse(json);

        Assert.NotNull(evt);
        Assert.Null(evt.GatewaySubscriptionId);
    }

    // ---------------------------------------------------------------- subscription events

    [Fact]
    public void Subscription_updated_returns_subscription_updated_with_object_id()
    {
        var evt = Parse(SubscriptionUpdated);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionUpdated, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
        Assert.Null(evt.UserId);
    }

    [Fact]
    public void Subscription_deleted_returns_subscription_ended()
    {
        var evt = Parse(SubscriptionDeleted);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionEnded, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
    }

    [Theory]
    [InlineData("sub_a b")]
    [InlineData("abc")]
    public void Subscription_with_malformed_id_has_null_subscription_id(string id)
    {
        var evt = Parse(SubscriptionUpdatedWithId(id));

        Assert.NotNull(evt);
        Assert.Null(evt.GatewaySubscriptionId);
    }

    // ---------------------------------------------------------------- invoice events

    [Fact]
    public void Invoice_payment_failed_nested_format_returns_subscription_updated_with_id()
    {
        var evt = Parse(InvoiceFailedNested);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionUpdated, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
    }

    [Fact]
    public void Invoice_payment_failed_legacy_format_returns_subscription_updated_with_id()
    {
        var evt = Parse(InvoiceFailedLegacy);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionUpdated, evt.Type);
        Assert.Equal("sub_abc123", evt.GatewaySubscriptionId);
    }

    [Fact]
    public void Standalone_invoice_without_subscription_is_an_event_with_null_ids()
    {
        var evt = Parse(InvoiceAvulsa);

        Assert.NotNull(evt);
        Assert.Equal(BillingEventTypes.SubscriptionUpdated, evt.Type);
        Assert.Null(evt.GatewaySubscriptionId);
        Assert.Null(evt.UserId);
    }

    // ---------------------------------------------------------------- unknown types and envelope

    [Fact]
    public void Unknown_event_type_keeps_stripe_type_with_null_ids()
    {
        var evt = Parse(ChargeSucceeded);

        Assert.NotNull(evt);
        Assert.Equal("charge.succeeded", evt.Type);
        Assert.Null(evt.GatewaySubscriptionId);
        Assert.Null(evt.UserId);
        Assert.False(BillingEventTypes.IsKnown(evt.Type));
    }

    [Fact]
    public void Known_billing_event_types_are_recognised()
    {
        Assert.True(BillingEventTypes.IsKnown(BillingEventTypes.CheckoutCompleted));
        Assert.True(BillingEventTypes.IsKnown(BillingEventTypes.SubscriptionUpdated));
        Assert.True(BillingEventTypes.IsKnown(BillingEventTypes.SubscriptionEnded));
    }

    [Theory]
    [InlineData("""{"object":"event","type":"customer.subscription.updated"}""")]
    [InlineData("""{"id":"evt_1","object":"event"}""")]
    [InlineData("[]")]
    public void Body_without_event_id_or_type_is_not_an_event(string json)
    {
        Assert.Null(Parse(json));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Event_id_is_the_stripe_evt_id(string json)
    {
        var evt = Parse(json);

        Assert.NotNull(evt);
        Assert.StartsWith("evt_", evt.EventId, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Sample_payloads_are_well_under_64_kb(string json)
    {
        Assert.True(Encoding.UTF8.GetByteCount(json) < 65536);
    }

    public static TheoryData<string> Samples()
    {
        var data = new TheoryData<string>();
        foreach (var json in new[]
        {
            CheckoutSubscription(),
            CheckoutPayment,
            SubscriptionUpdated,
            SubscriptionDeleted,
            InvoiceFailedNested,
            InvoiceFailedLegacy,
            InvoiceAvulsa,
            ChargeSucceeded,
        })
        {
            data.Add(json);
        }

        return data;
    }
}
