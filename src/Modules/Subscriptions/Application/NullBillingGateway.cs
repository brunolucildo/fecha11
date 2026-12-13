namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>Gateway do provedor <c>None</c> (padrão): nada de cobrança; todo uso é recusado antes de chegar aqui.</summary>
public sealed class NullBillingGateway : IBillingGateway
{
    public Task<string> CreateCheckoutAsync(Guid userId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Cobrança desligada.");

    public Task CancelAtPeriodEndAsync(string gatewaySubscriptionId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Cobrança desligada.");

    public Task<GatewaySubscriptionState?> GetSubscriptionAsync(string gatewaySubscriptionId, CancellationToken cancellationToken) =>
        Task.FromResult<GatewaySubscriptionState?>(null);

    public BillingEvent? ParseWebhook(string rawBody, string? signatureHeader, DateTimeOffset now) => null;
}
