namespace Fecha11.Modules.Subscriptions.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Subscriptions (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>Janela fixa por usuário, <c>RateLimiting:SubscriptionActions:PermitLimit</c> (padrão 10/min): assinar e cancelar (spec 0029).</summary>
    public const string SubscriptionActions = "SubscriptionActions";

    /// <summary>Janela fixa por IP, <c>RateLimiting:BillingWebhook:PermitLimit</c> (padrão 120/min): webhook do gateway (spec 0029).</summary>
    public const string BillingWebhook = "BillingWebhook";
}
