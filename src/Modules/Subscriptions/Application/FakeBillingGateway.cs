using System.Collections.Concurrent;
using System.Text.Json;

namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>
/// Gateway em memória para testes e desenvolvimento (spec 0029, ADR 0033); só é registrado em Development.
/// Passa pelo mesmo caminho do real: o estado só entra no sistema por webhook assinado + <c>GetSubscriptionAsync</c>.
/// </summary>
public sealed class FakeBillingGateway(BillingOptions options, TimeProvider timeProvider) : IBillingGateway
{
    private readonly ConcurrentDictionary<string, GatewaySubscriptionState> _subscriptions = new();

    public Task<string> CreateCheckoutAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult($"/assinatura/checkout-simulado");

    public Task CancelAtPeriodEndAsync(string gatewaySubscriptionId, CancellationToken cancellationToken)
    {
        _subscriptions.AddOrUpdate(
            gatewaySubscriptionId,
            _ => throw new InvalidOperationException("Assinatura desconhecida no gateway simulado."),
            (_, current) => current with { CancelAtPeriodEnd = true });
        return Task.CompletedTask;
    }

    public Task<GatewaySubscriptionState?> GetSubscriptionAsync(string gatewaySubscriptionId, CancellationToken cancellationToken) =>
        Task.FromResult(_subscriptions.TryGetValue(gatewaySubscriptionId, out var state) ? state : null);

    public BillingEvent? ParseWebhook(string rawBody, string? signatureHeader, DateTimeOffset now)
    {
        if (!WebhookSignature.Verify(options.WebhookSecret, signatureHeader, rawBody, now))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var id = root.GetProperty("id").GetString();
            var type = root.GetProperty("type").GetString();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(type))
            {
                return null;
            }

            var subId = root.TryGetProperty("subscriptionId", out var s) ? s.GetString() : null;
            Guid? userId = root.TryGetProperty("userId", out var u) && Guid.TryParse(u.GetString(), out var g) ? g : null;
            return new BillingEvent(id, type, subId, userId);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    // ---- Controle do simulador (testes e endpoint de desenvolvimento) ----

    /// <summary>Cria no gateway uma assinatura ativa por 30 dias e devolve o id gerado.</summary>
    public string StartSubscription(Guid userId, TimeSpan? period = null)
    {
        var id = $"fake_sub_{Guid.NewGuid():N}";
        _subscriptions[id] = new GatewaySubscriptionState(
            id,
            $"fake_cus_{userId:N}",
            GatewaySubscriptionStatus.Active,
            timeProvider.GetUtcNow() + (period ?? TimeSpan.FromDays(30)),
            CancelAtPeriodEnd: false,
            EndedByPaymentFailure: false);
        return id;
    }

    /// <summary>Substitui o estado de uma assinatura (simula o gateway mudando: falha de cobrança, fim do período...).</summary>
    public void SetState(string subscriptionId, Func<GatewaySubscriptionState, GatewaySubscriptionState> change) =>
        _subscriptions.AddOrUpdate(
            subscriptionId,
            _ => throw new InvalidOperationException("Assinatura desconhecida no gateway simulado."),
            (_, current) => change(current));

    /// <summary>Monta um webhook assinado (corpo bruto e cabeçalho) para alimentar o mesmo handler do real.</summary>
    public (string Body, string Signature) CreateSignedEvent(string type, string? subscriptionId, Guid? userId, string? eventId = null)
    {
        var body = JsonSerializer.Serialize(new
        {
            id = eventId ?? $"evt_{Guid.NewGuid():N}",
            type,
            subscriptionId,
            userId = userId?.ToString(),
        });
        return (body, WebhookSignature.Sign(options.WebhookSecret, timeProvider.GetUtcNow(), body));
    }
}
