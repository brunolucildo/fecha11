using Fecha11.Modules.Subscriptions.Domain;
using Fecha11.Modules.Subscriptions.Infrastructure;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fecha11.Modules.Subscriptions.Application;

public enum SubscriptionOutcome
{
    Ok,
    Unavailable,
    AlreadySubscribed,
    NoActiveSubscription,
    InvalidSignature,
    GatewayUnavailable,
}

/// <summary>Resultado da reconciliação: assinaturas atualizadas e falhas de consulta ao gateway (sem ids).</summary>
public sealed record ReconcileResult(int Changed, int Failed);

public sealed record SubscriptionView(
    bool Enabled,
    string Status,
    bool Entitled,
    bool CancelAtPeriodEnd,
    DateTimeOffset? CurrentPeriodEnd,
    int FreeMatchLimit,
    string? PlanPriceLabel);

/// <summary>Casos de uso da assinatura do organizador (spec 0029): consulta, checkout, cancelamento e webhook.</summary>
public sealed class SubscriptionUseCases(
    DbContext dbContext,
    IBillingGateway gateway,
    BillingOptions options,
    TimeProvider timeProvider,
    INotificationPublisher notificationPublisher)
{
    public async Task<SubscriptionView> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return new SubscriptionView(false, "none", false, false, null, options.FreeActiveMatchLimit, null);
        }

        var subscription = await dbContext.Set<OrganizerSubscription>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        var entitled = SubscriptionEntitlement.IsEntitled(subscription, timeProvider.GetUtcNow(), Grace);

        // Expirada por prazo sem notícia do gateway: para o usuário é "encerrada".
        var status = subscription is null ? "none" : entitled ? subscription.Status.ToString().ToLowerInvariant() : "ended";
        return new SubscriptionView(
            true,
            status,
            entitled,
            entitled && subscription!.CancelAtPeriodEnd,
            entitled ? subscription!.CurrentPeriodEnd : null,
            options.FreeActiveMatchLimit,
            string.IsNullOrWhiteSpace(options.PlanPriceLabel) ? null : options.PlanPriceLabel);
    }

    public async Task<(SubscriptionOutcome Outcome, string? Url)> CheckoutAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return (SubscriptionOutcome.Unavailable, null);
        }

        var existing = await dbContext.Set<OrganizerSubscription>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (SubscriptionEntitlement.IsEntitled(existing, timeProvider.GetUtcNow(), Grace))
        {
            return (SubscriptionOutcome.AlreadySubscribed, null);
        }

        try
        {
            var url = await gateway.CreateCheckoutAsync(userId, cancellationToken);
            return (SubscriptionOutcome.Ok, url);
        }
        catch (BillingGatewayException)
        {
            return (SubscriptionOutcome.Unavailable, null);
        }
    }

    /// <summary>Cancela ao fim do período pago; idempotente se já estiver agendado.</summary>
    public async Task<SubscriptionOutcome> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return SubscriptionOutcome.Unavailable;
        }

        var subscription = await dbContext.Set<OrganizerSubscription>()
            .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (!SubscriptionEntitlement.IsEntitled(subscription, timeProvider.GetUtcNow(), Grace))
        {
            return SubscriptionOutcome.NoActiveSubscription;
        }

        if (subscription!.CancelAtPeriodEnd)
        {
            return SubscriptionOutcome.Ok;
        }

        GatewaySubscriptionState? state;
        try
        {
            await gateway.CancelAtPeriodEndAsync(subscription.GatewaySubscriptionId, cancellationToken);
        }
        catch (BillingGatewayException)
        {
            return SubscriptionOutcome.Unavailable;
        }

        try
        {
            state = await gateway.GetSubscriptionAsync(subscription.GatewaySubscriptionId, cancellationToken);
        }
        catch (BillingGatewayException)
        {
            // O cancelamento já valeu no gateway; sem o estado novo, só marca o agendamento localmente.
            state = null;
        }

        if (state is not null)
        {
            Apply(subscription, state);
        }
        else
        {
            subscription.CancelAtPeriodEnd = true;
            subscription.UpdatedAt = timeProvider.GetUtcNow();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return SubscriptionOutcome.Ok;
    }

    /// <summary>
    /// Processa um webhook do gateway (spec 0029, A2–A4): assinatura inválida → <c>InvalidSignature</c>; evento
    /// desconhecido ou repetido → <c>Ok</c> sem efeito. O estado vem sempre do gateway, nunca do corpo.
    /// </summary>
    public async Task<SubscriptionOutcome> HandleWebhookAsync(string rawBody, string? signatureHeader, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var billingEvent = gateway.ParseWebhook(rawBody, signatureHeader, now);
        if (billingEvent is null)
        {
            return SubscriptionOutcome.InvalidSignature;
        }

        if (!BillingEventTypes.IsKnown(billingEvent.Type) || string.IsNullOrEmpty(billingEvent.GatewaySubscriptionId)
            || billingEvent.EventId.Length > 200)
        {
            return SubscriptionOutcome.Ok;
        }

        if (await dbContext.Set<BillingWebhookEvent>().AnyAsync(e => e.EventId == billingEvent.EventId, cancellationToken))
        {
            return SubscriptionOutcome.Ok;
        }

        GatewaySubscriptionState? state;
        try
        {
            state = await gateway.GetSubscriptionAsync(billingEvent.GatewaySubscriptionId, cancellationToken);
        }
        catch (BillingGatewayException)
        {
            // Não grava o evento: o gateway reenvia e a próxima tentativa processa.
            return SubscriptionOutcome.GatewayUnavailable;
        }

        if (state is not null)
        {
            var subscription = await dbContext.Set<OrganizerSubscription>()
                .FirstOrDefaultAsync(s => s.GatewaySubscriptionId == state.GatewaySubscriptionId, cancellationToken);

            if (subscription is null && billingEvent.UserId is { } userId)
            {
                // Reassinatura depois de encerrada: reaproveita a linha do usuário (um registro por usuário).
                subscription = await dbContext.Set<OrganizerSubscription>()
                    .FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
                if (subscription is null)
                {
                    subscription = new OrganizerSubscription { Id = Guid.NewGuid(), UserId = userId, CreatedAt = now };
                    dbContext.Set<OrganizerSubscription>().Add(subscription);
                }
            }

            if (subscription is not null)
            {
                Apply(subscription, state);
            }
        }

        dbContext.Set<BillingWebhookEvent>().Add(new BillingWebhookEvent { EventId = billingEvent.EventId, ReceivedAt = now });
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BillingWebhookEventConfiguration.PrimaryKeyName,
        })
        {
            // Entrega concorrente do mesmo evento: o outro processamento já gravou tudo.
            return SubscriptionOutcome.Ok;
        }

        return SubscriptionOutcome.Ok;
    }

    private TimeSpan Grace => TimeSpan.FromDays(options.GraceDays);

    /// <summary>
    /// Reconciliação (job): consulta ao gateway as assinaturas cujo período já venceu e aplica o estado real, para
    /// quem nunca recebeu webhook não ficar com benefício para sempre (spec 0029, A8). Devolve quantas mudaram e quantas
    /// falharam na consulta ao gateway (a falha de uma não impede as demais).
    /// </summary>
    public async Task<ReconcileResult> ReconcileAsync(CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return new ReconcileResult(0, 0);
        }

        var now = timeProvider.GetUtcNow();
        var due = await dbContext.Set<OrganizerSubscription>()
            .Where(s => s.Status != SubscriptionStatus.Ended && s.CurrentPeriodEnd < now)
            .OrderBy(s => s.CurrentPeriodEnd)
            .Take(200)
            .ToListAsync(cancellationToken);

        var changed = 0;
        var failed = 0;
        foreach (var subscription in due)
        {
            GatewaySubscriptionState? state;
            try
            {
                state = await gateway.GetSubscriptionAsync(subscription.GatewaySubscriptionId, cancellationToken);
            }
            catch (BillingGatewayException)
            {
                failed++;
                continue;
            }

            if (state is null)
            {
                continue;
            }

            Apply(subscription, state);
            changed++;
        }

        if (changed > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new ReconcileResult(changed, failed);
    }

    private void Apply(OrganizerSubscription subscription, GatewaySubscriptionState state)
    {
        var wasEnded = subscription.Status == SubscriptionStatus.Ended;
        subscription.GatewaySubscriptionId = state.GatewaySubscriptionId;
        subscription.GatewayCustomerId = state.GatewayCustomerId;
        subscription.Status = state.Status switch
        {
            GatewaySubscriptionStatus.Active => SubscriptionStatus.Active,
            GatewaySubscriptionStatus.PastDue => SubscriptionStatus.PastDue,
            _ => SubscriptionStatus.Ended,
        };
        subscription.CurrentPeriodEnd = state.CurrentPeriodEnd;
        subscription.CancelAtPeriodEnd = state.CancelAtPeriodEnd;
        subscription.UpdatedAt = timeProvider.GetUtcNow();

        if (!wasEnded && subscription.Status == SubscriptionStatus.Ended && state.EndedByPaymentFailure)
        {
            // Mesma transação do estado; a chave deduplica webhook e job para o mesmo fim de período.
            notificationPublisher.Publish(new NotificationRequest(
                NotificationTypes.SubscriptionPaymentFailed,
                subscription.UserId,
                null,
                null,
                null,
                null,
                $"subscription-payment-failed:{subscription.GatewaySubscriptionId}:{state.CurrentPeriodEnd.ToUnixTimeSeconds()}"));
        }
    }
}
