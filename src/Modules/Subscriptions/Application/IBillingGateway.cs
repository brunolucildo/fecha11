namespace Fecha11.Modules.Subscriptions.Application;

public enum GatewaySubscriptionStatus
{
    Active,
    PastDue,
    Ended,
}

/// <summary>Estado absoluto da assinatura no gateway (fonte da verdade; o corpo do webhook não é confiado).</summary>
/// <param name="EndedByPaymentFailure">Encerrada porque as tentativas de cobrança acabaram (e não por cancelamento do organizador).</param>
public sealed record GatewaySubscriptionState(
    string GatewaySubscriptionId,
    string GatewayCustomerId,
    GatewaySubscriptionStatus Status,
    DateTimeOffset CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    bool EndedByPaymentFailure);

/// <summary>
/// Evento de webhook já com a assinatura verificada. <paramref name="UserId"/> só vem do que o servidor gravou no
/// checkout (referência do cliente), nunca de campo livre do corpo.
/// </summary>
public sealed record BillingEvent(string EventId, string Type, string? GatewaySubscriptionId, Guid? UserId);

/// <summary>
/// Porta do gateway de cobrança recorrente (spec 0029, ADR 0033): só a assinatura do organizador; nada de
/// pagamento de partida (spec 0028). O adaptador real do Stripe fica para uma spec seguinte.
/// </summary>
public interface IBillingGateway
{
    /// <summary>Cria a sessão de checkout e devolve a URL para onde o organizador é enviado.</summary>
    Task<string> CreateCheckoutAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Agenda o cancelamento para o fim do período já pago.</summary>
    Task CancelAtPeriodEndAsync(string gatewaySubscriptionId, CancellationToken cancellationToken);

    /// <summary>Estado atual no gateway; <c>null</c> se ele não conhece a assinatura.</summary>
    Task<GatewaySubscriptionState?> GetSubscriptionAsync(string gatewaySubscriptionId, CancellationToken cancellationToken);

    /// <summary>Verifica a assinatura do webhook (corpo bruto + cabeçalho) e devolve o evento; <c>null</c> se inválido.</summary>
    BillingEvent? ParseWebhook(string rawBody, string? signatureHeader, DateTimeOffset now);
}

/// <summary>Tipos de evento que o handler entende; qualquer outro é aceito (200) sem efeito.</summary>
public static class BillingEventTypes
{
    public const string CheckoutCompleted = "checkout.completed";

    public const string SubscriptionUpdated = "subscription.updated";

    public const string SubscriptionEnded = "subscription.ended";

    public static bool IsKnown(string type) =>
        type is CheckoutCompleted or SubscriptionUpdated or SubscriptionEnded;
}
