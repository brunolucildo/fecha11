using System.Text.Json;
using System.Text.RegularExpressions;
using Fecha11.Modules.Subscriptions.Application;

namespace Fecha11.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Traduz o evento do webhook do Stripe (já com a assinatura verificada) para <see cref="BillingEvent"/>.
/// Puro: só lê o JSON. O estado da assinatura nunca vem do corpo (sempre relido por <c>GetSubscriptionAsync</c>).
/// </summary>
internal static partial class StripeEventParser
{
    [GeneratedRegex(@"^sub_[A-Za-z0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SubscriptionIdPattern();

    /// <summary>Só ids no formato <c>sub_…</c> entram em caminho de URL ou em consulta.</summary>
    public static bool IsValidSubscriptionId(string? id) => id is not null && SubscriptionIdPattern().IsMatch(id);

    /// <summary>
    /// Devolve <c>null</c> só se o corpo não tem a forma de um evento (sem <c>id</c> ou <c>type</c>). Evento válido sem
    /// assinatura de interesse vira <see cref="BillingEvent"/> com ids nulos (a API responde 200 sem efeito).
    /// </summary>
    public static BillingEvent? Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var eventId = ReadString(root, "id");
        var stripeType = ReadString(root, "type");
        if (string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(stripeType))
        {
            return null;
        }

        JsonElement? data = null;
        if (root.TryGetProperty("data", out var dataElement)
            && dataElement.ValueKind == JsonValueKind.Object
            && dataElement.TryGetProperty("object", out var obj)
            && obj.ValueKind == JsonValueKind.Object)
        {
            data = obj;
        }

        return stripeType switch
        {
            "checkout.session.completed" => ParseCheckout(eventId, data),
            "customer.subscription.updated" => ForSubscription(eventId, BillingEventTypes.SubscriptionUpdated, ReadSubscriptionId(data)),
            "customer.subscription.deleted" => ForSubscription(eventId, BillingEventTypes.SubscriptionEnded, ReadSubscriptionId(data)),
            "invoice.payment_failed" => ForSubscription(eventId, BillingEventTypes.SubscriptionUpdated, ReadInvoiceSubscriptionId(data)),
            _ => new BillingEvent(eventId, stripeType, null, null),
        };
    }

    private static BillingEvent ParseCheckout(string eventId, JsonElement? data)
    {
        if (data is not { } session || ReadString(session, "mode") != "subscription")
        {
            return new BillingEvent(eventId, BillingEventTypes.CheckoutCompleted, null, null);
        }

        var subscriptionId = ReadString(session, "subscription");
        if (!IsValidSubscriptionId(subscriptionId))
        {
            return new BillingEvent(eventId, BillingEventTypes.CheckoutCompleted, null, null);
        }

        Guid? userId = Guid.TryParse(ReadString(session, "client_reference_id"), out var parsed) ? parsed : null;
        return new BillingEvent(eventId, BillingEventTypes.CheckoutCompleted, subscriptionId, userId);
    }

    private static BillingEvent ForSubscription(string eventId, string type, string? subscriptionId) =>
        new(eventId, type, subscriptionId, null);

    /// <summary>Em <c>customer.subscription.*</c> o objeto do evento é a própria assinatura.</summary>
    private static string? ReadSubscriptionId(JsonElement? data)
    {
        var id = data is { } obj ? ReadString(obj, "id") : null;
        return IsValidSubscriptionId(id) ? id : null;
    }

    /// <summary>
    /// Em <c>invoice.*</c> (API recente) fica em <c>parent.subscription_details.subscription</c>; versões antigas
    /// usavam <c>subscription</c> na raiz da fatura.
    /// </summary>
    private static string? ReadInvoiceSubscriptionId(JsonElement? data)
    {
        if (data is not { } invoice)
        {
            return null;
        }

        string? id = null;
        if (invoice.TryGetProperty("parent", out var parent)
            && parent.ValueKind == JsonValueKind.Object
            && parent.TryGetProperty("subscription_details", out var details)
            && details.ValueKind == JsonValueKind.Object)
        {
            id = ReadString(details, "subscription");
        }

        id ??= ReadString(invoice, "subscription");
        return IsValidSubscriptionId(id) ? id : null;
    }

    /// <summary>Lê uma propriedade só se for string; ausente, nula ou de outro tipo vira <c>null</c>.</summary>
    internal static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
