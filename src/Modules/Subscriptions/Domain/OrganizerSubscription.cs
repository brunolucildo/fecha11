namespace Fecha11.Modules.Subscriptions.Domain;

/// <summary>Estado da assinatura segundo o gateway (spec 0029). Gravado como texto.</summary>
public enum SubscriptionStatus
{
    /// <summary>Paga e vigente (inclusive com cancelamento agendado para o fim do período).</summary>
    Active,

    /// <summary>Cobrança recusada, gateway ainda tentando (carência: os benefícios continuam, com prazo).</summary>
    PastDue,

    /// <summary>Encerrada (cancelada ao fim do período ou cobrança desistida); sem benefícios.</summary>
    Ended,
}

/// <summary>
/// Assinatura do organizador (spec 0029, ADR 0033): só o estado local espelhado do gateway; nenhum dado de
/// cartão. <see cref="UserId"/> é FK lógica para <c>AspNetUsers</c> (<c>Restrict</c>, declarada só no host).
/// Os ids do gateway nunca saem na API.
/// </summary>
public sealed class OrganizerSubscription
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public SubscriptionStatus Status { get; set; }

    public string GatewayCustomerId { get; set; } = string.Empty;

    public string GatewaySubscriptionId { get; set; } = string.Empty;

    /// <summary>Fim do período já pago (o benefício vale até aqui, mais a carência se não houver cancelamento).</summary>
    public DateTimeOffset CurrentPeriodEnd { get; set; }

    /// <summary>O organizador cancelou: continua até <see cref="CurrentPeriodEnd"/> e depois volta ao plano gratuito.</summary>
    public bool CancelAtPeriodEnd { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Evento do gateway já processado (idempotência do webhook, spec 0029 A3): <see cref="EventId"/> é a chave.</summary>
public sealed class BillingWebhookEvent
{
    public string EventId { get; set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; set; }
}
