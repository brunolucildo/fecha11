using System.Net;
using System.Text.Json;
using Fecha11.Modules.Subscriptions.Application;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Adaptador do Stripe para <see cref="IBillingGateway"/> via REST (sem <c>Stripe.net</c>; ADR 0040). O
/// <see cref="HttpClient"/> chega com <c>BaseAddress</c>, <c>Authorization</c> e demais cabeçalhos fixos; aqui só se
/// acrescenta, por requisição, <c>Stripe-Version</c> e <c>Idempotency-Key</c>. Sem retry. Toda falha vira
/// <see cref="BillingGatewayException"/> com mensagem fixa: nunca ids, corpo, <c>error.message</c>, chave nem segredo.
/// </summary>
public sealed class StripeBillingGateway(
    HttpClient httpClient,
    StripeGatewayOptions options,
    ILogger<StripeBillingGateway>? logger = null) : IBillingGateway
{
    /// <summary>
    /// Versão da API do Stripe fixada nas chamadas e esperada nos eventos do endpoint do webhook. Conferida em
    /// 2026-12-18 em https://docs.stripe.com/api/versioning ("The current version is 2026-12-16.endive"); nessa versão
    /// <c>current_period_end</c> fica em <c>items.data[]</c> (https://docs.stripe.com/api/subscriptions/object) e o id da
    /// assinatura em <c>invoice.parent.subscription_details.subscription</c> (https://docs.stripe.com/api/invoices/object).
    /// </summary>
    public const string StripeApiVersion = "2026-12-16.endive";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private const string CheckoutHost = "checkout.stripe.com";

    public async Task<string> CreateCheckoutAsync(Guid userId, CancellationToken cancellationToken)
    {
        var id = userId.ToString("D");
        var form = new List<KeyValuePair<string, string>>
        {
            new("mode", "subscription"),
            new("line_items[0][price]", options.PriceId),
            new("line_items[0][quantity]", "1"),
            new("allowed_payment_method_types[0]", "card"),
            new("client_reference_id", id),
            new("subscription_data[metadata][user_id]", id),
            new("locale", "pt-BR"),
            new("success_url", $"{options.FrontendBaseUrl}/assinatura?checkout=sucesso"),
            new("cancel_url", $"{options.FrontendBaseUrl}/assinatura?checkout=cancelado"),
        };

        using var body = await SendAsync(HttpMethod.Post, "v1/checkout/sessions", form, allowNotFound: false, cancellationToken);
        try
        {
            var url = StripeEventParser.ReadString(body!.RootElement, "url");
            if (url is not null
                && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && string.Equals(uri.Host, CheckoutHost, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(uri.UserInfo))
            {
                return url;
            }
        }
        catch (Exception ex) when (IsUnexpectedShape(ex))
        {
            throw Failure(ex);
        }

        throw Failure();
    }

    public async Task CancelAtPeriodEndAsync(string gatewaySubscriptionId, CancellationToken cancellationToken)
    {
        var path = SubscriptionPath(gatewaySubscriptionId);
        var form = new List<KeyValuePair<string, string>> { new("cancel_at_period_end", "true") };
        using var body = await SendAsync(HttpMethod.Post, path, form, allowNotFound: false, cancellationToken);
    }

    public async Task<GatewaySubscriptionState?> GetSubscriptionAsync(string gatewaySubscriptionId, CancellationToken cancellationToken)
    {
        var path = SubscriptionPath(gatewaySubscriptionId);
        using var body = await SendAsync(HttpMethod.Get, path, form: null, allowNotFound: true, cancellationToken);
        if (body is null)
        {
            return null;
        }

        try
        {
            return MapSubscription(gatewaySubscriptionId, body.RootElement);
        }
        catch (Exception ex) when (IsUnexpectedShape(ex))
        {
            throw Failure(ex);
        }
    }

    public BillingEvent? ParseWebhook(string rawBody, string? signatureHeader, DateTimeOffset now)
    {
        if (!WebhookSignature.Verify(options.WebhookSecret, signatureHeader, rawBody, now))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawBody);
            var apiVersion = StripeEventParser.ReadString(document.RootElement, "api_version");
            if (apiVersion is not null && apiVersion != StripeApiVersion)
            {
                logger?.LogWarning(
                    "Evento do Stripe com api_version {EventVersion} diferente da esperada {ExpectedVersion}; confira a versão do endpoint do webhook.",
                    apiVersion,
                    StripeApiVersion);
            }

            return StripeEventParser.Parse(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string SubscriptionPath(string gatewaySubscriptionId)
    {
        if (!StripeEventParser.IsValidSubscriptionId(gatewaySubscriptionId))
        {
            throw Failure();
        }

        return $"v1/subscriptions/{Uri.EscapeDataString(gatewaySubscriptionId)}";
    }

    private static GatewaySubscriptionState MapSubscription(string requestedId, JsonElement subscription)
    {
        var status = MapStatus(Required(subscription, "status").GetString());
        var cancelAtPeriodEnd = Required(subscription, "cancel_at_period_end").GetBoolean();
        var customerId = ReadCustomerId(Required(subscription, "customer"));

        // current_period_end vive em cada item da assinatura (API 2025-03-31.basil em diante); vale o maior.
        long? periodEnd = null;
        if (subscription.TryGetProperty("items", out var items)
            && items.ValueKind == JsonValueKind.Object
            && items.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("current_period_end", out var end) && end.ValueKind == JsonValueKind.Number)
                {
                    var value = end.GetInt64();
                    periodEnd = periodEnd is null ? value : Math.Max(periodEnd.Value, value);
                }
            }
        }

        if (periodEnd is null && status == GatewaySubscriptionStatus.Ended)
        {
            periodEnd = ReadUnix(subscription, "ended_at") ?? ReadUnix(subscription, "canceled_at");
        }

        if (periodEnd is null)
        {
            throw new BillingGatewayException();
        }

        var endedByPaymentFailure = string.Equals(Required(subscription, "status").GetString(), "canceled", StringComparison.Ordinal)
            && subscription.TryGetProperty("cancellation_details", out var details)
            && StripeEventParser.ReadString(details, "reason") == "payment_failed";

        return new GatewaySubscriptionState(
            requestedId,
            customerId,
            status,
            DateTimeOffset.FromUnixTimeSeconds(periodEnd.Value),
            cancelAtPeriodEnd,
            endedByPaymentFailure);
    }

    /// <summary>Fail-closed: só <c>active</c>/<c>trialing</c> e <c>past_due</c> concedem algo; o resto encerra.</summary>
    private static GatewaySubscriptionStatus MapStatus(string? status) => status switch
    {
        "active" or "trialing" => GatewaySubscriptionStatus.Active,
        "past_due" => GatewaySubscriptionStatus.PastDue,
        _ => GatewaySubscriptionStatus.Ended,
    };

    private static string ReadCustomerId(JsonElement customer)
    {
        var id = customer.ValueKind == JsonValueKind.Object
            ? StripeEventParser.ReadString(customer, "id")
            : customer.ValueKind == JsonValueKind.String ? customer.GetString() : null;
        return string.IsNullOrEmpty(id) ? throw new BillingGatewayException() : id;
    }

    private static long? ReadUnix(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;

    private static JsonElement Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null
            ? value
            : throw new BillingGatewayException();

    private static bool IsUnexpectedShape(Exception ex) =>
        ex is JsonException or InvalidOperationException or FormatException or ArgumentOutOfRangeException or OverflowException;

    private static BillingGatewayException Failure(Exception? inner = null) =>
        inner is null ? new BillingGatewayException() : new BillingGatewayException("Falha ao comunicar com o gateway de cobrança.", inner);

    /// <summary>
    /// Envia a requisição com timeout total de 10 s. Devolve o JSON da resposta 2xx, ou <c>null</c> no 404 permitido.
    /// O chamador descarta o documento.
    /// </summary>
    private async Task<JsonDocument?> SendAsync(
        HttpMethod method,
        string path,
        List<KeyValuePair<string, string>>? form,
        bool allowNotFound,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        using var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Stripe-Version", StripeApiVersion);
        if (form is not null)
        {
            request.Content = new FormUrlEncodedContent(form);
            // Chave nova a cada chamada lógica: nunca determinística por usuário (evita reaproveitar uma sessão vencida).
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("D"));
        }

        try
        {
            using var response = await httpClient.SendAsync(request, timeout.Token);
            var content = await response.Content.ReadAsStringAsync(timeout.Token);

            if (response.StatusCode == HttpStatusCode.NotFound && allowNotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                LogRejection(response.StatusCode, content);
                throw Failure();
            }

            return JsonDocument.Parse(content);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw Failure(ex);
        }
    }

    /// <summary>Registra só o status HTTP e <c>error.type</c>/<c>error.code</c>; nunca o corpo nem <c>error.message</c>.</summary>
    private void LogRejection(HttpStatusCode status, string content)
    {
        if (logger is null)
        {
            return;
        }

        string? type = null;
        string? code = null;
        try
        {
            using var document = JsonDocument.Parse(content);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                type = StripeEventParser.ReadString(error, "type");
                code = StripeEventParser.ReadString(error, "code");
            }
        }
        catch (JsonException)
        {
            // Corpo ilegível: registra só o status.
        }

        logger.LogWarning(
            "Stripe recusou a chamada (HTTP {Status}, error.type {ErrorType}, error.code {ErrorCode}).",
            (int)status,
            type,
            code);
    }
}
