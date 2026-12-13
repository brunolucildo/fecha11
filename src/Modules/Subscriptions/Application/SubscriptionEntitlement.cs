using Fecha11.Modules.Subscriptions.Domain;

namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>
/// Direito aos benefícios (spec 0029, R2/R5/R6, ADR 0033), sempre com prazo: não depende de job nem de webhook
/// para expirar. Cancelamento pedido vale até o fim do período pago, sem carência; os demais (ativa e em atraso)
/// valem até o fim do período mais a carência configurada, caso o gateway nunca avise.
/// </summary>
public static class SubscriptionEntitlement
{
    public static bool IsEntitled(OrganizerSubscription? subscription, DateTimeOffset now, TimeSpan grace)
    {
        if (subscription is null || subscription.Status == SubscriptionStatus.Ended)
        {
            return false;
        }

        return subscription.CancelAtPeriodEnd
            ? now < subscription.CurrentPeriodEnd
            : now < subscription.CurrentPeriodEnd + grace;
    }
}
