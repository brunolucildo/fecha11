using Fecha11.Modules.Subscriptions.Domain;
using Fecha11.Shared.Contracts.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>Implementação de <see cref="IOrganizerSubscriptionLookup"/> (spec 0029); só leitura.</summary>
public sealed class OrganizerSubscriptionLookup(DbContext dbContext, BillingOptions options, TimeProvider timeProvider)
    : IOrganizerSubscriptionLookup
{
    public bool IsEnabled => options.Enabled;

    public int FreeActiveMatchLimit => options.FreeActiveMatchLimit;

    public async Task<bool> IsEntitledAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return false;
        }

        var subscription = await dbContext.Set<OrganizerSubscription>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

        return SubscriptionEntitlement.IsEntitled(subscription, timeProvider.GetUtcNow(), TimeSpan.FromDays(options.GraceDays));
    }

    public async Task<IReadOnlyList<Guid>> GetEntitledUserIdsAsync(CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return [];
        }

        var now = timeProvider.GetUtcNow();
        var graceCutoff = now - TimeSpan.FromDays(options.GraceDays);

        // Mesma regra de SubscriptionEntitlement, em SQL: cancelamento pedido vale até o fim do período;
        // os demais, até o fim do período mais a carência.
        return await dbContext.Set<OrganizerSubscription>()
            .AsNoTracking()
            .Where(s => s.Status != SubscriptionStatus.Ended
                && ((s.CancelAtPeriodEnd && s.CurrentPeriodEnd > now)
                    || (!s.CancelAtPeriodEnd && s.CurrentPeriodEnd > graceCutoff)))
            .Select(s => s.UserId)
            .ToListAsync(cancellationToken);
    }
}
