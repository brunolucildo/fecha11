using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.PushSending;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>
/// Job recorrente (spec 0020) que envia por Web Push as notificações em
/// <see cref="NotificationPushStatus.Pending"/> (outbox na própria
/// <see cref="Notification"/>), espelhando o job de e-mail (spec 0019):
/// órfãos em <c>Sending</c> há mais de 15 min viram <c>Failed</c>; pendentes
/// velhos (<c>Notifications:PushMaxAgeHours</c>, padrão 6) e lembretes de
/// ocorrência já iniciada viram <c>Skipped</c>, assim como os de usuários sem
/// nenhuma assinatura; o lote (<c>Notifications:PushBatchSize</c>, padrão 20) é
/// reivindicado com um único <c>FOR UPDATE SKIP LOCKED</c> em autocommit.
/// Por item, envia a cada dispositivo do usuário: 404/410 apaga a assinatura;
/// 400/401/403/413 é recusa permanente do aparelho; 429/5xx/rede é transitória
/// (até 3 tentativas, esperas de 1 e 5 min). Basta um dispositivo aceitar para o
/// item ser <c>Sent</c> (at-most-once). A allowlist de endpoints é revalidada
/// no envio. Nunca registra endpoint, chaves nem texto do push.
/// </summary>
[AutomaticRetry(Attempts = 0)]
public sealed class SendNotificationPushesJob(
    DbContext dbContext,
    NotificationPushRenderer renderer,
    IOccurrenceSummaryLookup occurrenceSummaryLookup,
    IWebPushSender sender,
    PushSubscriptionValidator validator,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<SendNotificationPushesJob> logger)
{
    private const int DefaultBatchSize = 20;
    private const int DefaultMaxAgeHours = 6;
    private const int MaxAttempts = 3;
    private const int ReminderCheckLimit = 200;
    private static readonly TimeSpan OrphanAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)];

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, configuration.GetValue("Notifications:PushBatchSize", DefaultBatchSize));
        var maxAge = TimeSpan.FromHours(Math.Max(1, configuration.GetValue("Notifications:PushMaxAgeHours", DefaultMaxAgeHours)));

        try
        {
            var now = timeProvider.GetUtcNow();

            var orphans = await FailOrphansAsync(now, cancellationToken);
            var expired = await SkipExpiredAsync(now, maxAge, cancellationToken);
            var withoutDevice = await SkipWithoutSubscriptionsAsync(cancellationToken);
            var claimed = await ClaimAsync(now, batchSize, cancellationToken);

            var counts = new RoundCounts();
            if (claimed.Count > 0)
            {
                await ProcessAsync(claimed, counts, cancellationToken);
            }

            if (orphans > 0)
            {
                logger.LogWarning(
                    "SendNotificationPushesJob: {OrphanCount} pushes presos em Sending há mais de 15 min foram marcados como Failed.",
                    orphans);
            }

            logger.LogInformation(
                "SendNotificationPushesJob concluído: {ClaimedCount} reivindicados, {SentCount} enviados, {RetryCount} para nova tentativa, {FailedCount} falhos, {SkippedCount} ignorados, {OrphanCount} órfãos, {ExpiredCount} expirados, {NoDeviceCount} sem dispositivo.",
                claimed.Count,
                counts.Sent,
                counts.Retry,
                counts.Failed,
                counts.Skipped,
                orphans,
                expired,
                withoutDevice);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "SendNotificationPushesJob falhou.");
            throw;
        }
    }

    private Task<int> FailOrphansAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limit = now - OrphanAfter;

        return dbContext.Set<Notification>()
            .Where(notification => notification.PushStatus == NotificationPushStatus.Sending
                && notification.PushClaimedAt < limit)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.PushStatus, NotificationPushStatus.Failed),
                cancellationToken);
    }

    /// <summary>Ignora pendentes velhos demais e lembretes de ocorrência que já começou.</summary>
    private async Task<int> SkipExpiredAsync(DateTimeOffset now, TimeSpan maxAge, CancellationToken cancellationToken)
    {
        var oldest = now - maxAge;
        var skipped = await dbContext.Set<Notification>()
            .Where(notification => notification.PushStatus == NotificationPushStatus.Pending
                && notification.CreatedAt < oldest)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.PushStatus, NotificationPushStatus.Skipped),
                cancellationToken);

        var reminders = await dbContext.Set<Notification>()
            .AsNoTracking()
            .Where(notification => notification.PushStatus == NotificationPushStatus.Pending
                && notification.Type == NotificationTypes.MatchReminder)
            .OrderBy(notification => notification.CreatedAt)
            .Select(notification => new { notification.Id, notification.PayloadJson })
            .Take(ReminderCheckLimit)
            .ToListAsync(cancellationToken);

        var occurrenceByNotification = reminders
            .Select(reminder => (reminder.Id, OccurrenceId: NotificationPayload.GetGuid(
                NotificationPayload.Parse(reminder.PayloadJson),
                NotificationPayload.OccurrenceId)))
            .Where(item => item.OccurrenceId is not null)
            .ToList();
        if (occurrenceByNotification.Count == 0)
        {
            return skipped;
        }

        var summaries = await occurrenceSummaryLookup.GetAsync(
            occurrenceByNotification.Select(item => item.OccurrenceId!.Value).Distinct().ToList(),
            cancellationToken);
        var startedIds = occurrenceByNotification
            .Where(item => summaries.TryGetValue(item.OccurrenceId!.Value, out var summary) && summary.StartsAt <= now)
            .Select(item => item.Id)
            .ToList();
        if (startedIds.Count == 0)
        {
            return skipped;
        }

        return skipped + await dbContext.Set<Notification>()
            .Where(notification => startedIds.Contains(notification.Id)
                && notification.PushStatus == NotificationPushStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.PushStatus, NotificationPushStatus.Skipped),
                cancellationToken);
    }

    /// <summary>
    /// Descarta de uma vez (um <c>UPDATE</c>) os pendentes de quem não tem
    /// nenhuma assinatura, para esses itens não ocuparem o lote.
    /// </summary>
    private Task<int> SkipWithoutSubscriptionsAsync(CancellationToken cancellationToken) =>
        dbContext.Set<Notification>()
            .Where(notification => notification.PushStatus == NotificationPushStatus.Pending
                && !dbContext.Set<PushSubscription>().Any(subscription => subscription.UserId == notification.UserId))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.PushStatus, NotificationPushStatus.Skipped),
                cancellationToken);

    private async Task<IReadOnlyList<Notification>> ClaimAsync(
        DateTimeOffset now,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<ClaimedRow>(
                $"""
                WITH c AS (
                    SELECT "Id" FROM "Notifications"
                    WHERE "PushStatus" = 1 AND ("PushNextAttemptAt" IS NULL OR "PushNextAttemptAt" <= {now})
                    ORDER BY "CreatedAt"
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED)
                UPDATE "Notifications" AS n
                SET "PushStatus" = 2, "PushAttempts" = n."PushAttempts" + 1, "PushClaimedAt" = {now}
                FROM c
                WHERE n."Id" = c."Id"
                RETURNING n."Id", n."UserId", n."Type", n."PayloadJson"::text AS "PayloadJson", n."CreatedAt", n."PushAttempts"
                """)
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(row => row.CreatedAt)
            .Select(row => new Notification
            {
                Id = row.Id,
                UserId = row.UserId,
                Type = row.Type,
                PayloadJson = row.PayloadJson,
                CreatedAt = row.CreatedAt,
                PushAttempts = row.PushAttempts,
                PushStatus = NotificationPushStatus.Sending,
            })
            .ToList();
    }

    private async Task ProcessAsync(IReadOnlyList<Notification> claimed, RoundCounts counts, CancellationToken cancellationToken)
    {
        ILookup<Guid, PushSubscription> subscriptions;
        IReadOnlyList<RenderedNotificationPush?> rendered;
        try
        {
            var userIds = claimed.Select(notification => notification.UserId).Distinct().ToList();
            subscriptions = (await dbContext.Set<PushSubscription>()
                    .AsNoTracking()
                    .Where(subscription => userIds.Contains(subscription.UserId))
                    .ToListAsync(cancellationToken))
                .ToLookup(subscription => subscription.UserId);
            rendered = await renderer.RenderAsync(claimed, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await ReleaseUnattemptedAsync(claimed, 0);
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(
                "SendNotificationPushesJob: falha ao preparar o lote ({ExceptionType}); itens voltam para nova tentativa.",
                exception.GetType().Name);

            foreach (var notification in claimed)
            {
                await PersistAsync(notification, DecideAfterTransientFailure(notification), counts);
            }

            return;
        }

        for (var index = 0; index < claimed.Count; index++)
        {
            var notification = claimed[index];
            if (cancellationToken.IsCancellationRequested)
            {
                // Este item ainda não foi tentado: volta a Pending junto com os seguintes.
                await ReleaseUnattemptedAsync(claimed, index);
                cancellationToken.ThrowIfCancellationRequested();
            }

            Outcome outcome;
            try
            {
                outcome = await SendOneAsync(notification, subscriptions[notification.UserId].ToList(), rendered[index], cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // O item em voo fica em Sending (órfão, at-most-once); só os não tentados voltam.
                await ReleaseUnattemptedAsync(claimed, index + 1);
                throw;
            }

            await PersistAsync(notification, outcome, counts);
        }
    }

    private async Task ReleaseUnattemptedAsync(IReadOnlyList<Notification> claimed, int fromIndex)
    {
        var ids = claimed.Skip(fromIndex).Select(notification => notification.Id).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        try
        {
            await dbContext.Set<Notification>()
                .Where(row => ids.Contains(row.Id) && row.PushStatus == NotificationPushStatus.Sending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.PushStatus, NotificationPushStatus.Pending)
                        .SetProperty(row => row.PushAttempts, row => (short)(row.PushAttempts - 1))
                        .SetProperty(row => row.PushNextAttemptAt, (DateTimeOffset?)null),
                    CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Não foi possível devolver {ItemCount} pushes não tentados a Pending no desligamento ({ExceptionType}); ficarão como órfãos.",
                ids.Count,
                exception.GetType().Name);
        }
    }

    private async Task<Outcome> SendOneAsync(
        Notification notification,
        IReadOnlyList<PushSubscription> devices,
        RenderedNotificationPush? rendered,
        CancellationToken cancellationToken)
    {
        if (devices.Count == 0 || rendered is null)
        {
            logger.LogInformation(
                "Push da notificação {NotificationId} ({Type}) ignorado: {Reason}.",
                notification.Id,
                notification.Type,
                devices.Count == 0 ? "sem dispositivo" : "tipo sem template");
            return new Outcome(NotificationPushStatus.Skipped, null);
        }

        var payload = rendered.ToJson();
        var sent = 0;
        var gone = 0;
        var permanent = 0;
        var transient = 0;

        foreach (var device in devices)
        {
            WebPushResult result;
            if (!validator.IsAllowedEndpoint(device.Endpoint))
            {
                // Allowlist revalidada no envio (config pode ter mudado): não envia e descarta a linha.
                result = WebPushResult.Gone;
            }
            else
            {
                try
                {
                    result = await sender.SendAsync(
                        new PushTarget(device.Endpoint, device.P256dh, device.Auth),
                        payload,
                        cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(
                        "Falha inesperada ao enviar push da notificação {NotificationId} ({ExceptionType}).",
                        notification.Id,
                        exception.GetType().Name);
                    result = WebPushResult.Transient;
                }
            }

            switch (result)
            {
                case WebPushResult.Sent:
                    sent++;
                    break;
                case WebPushResult.Gone:
                    gone++;
                    await DeleteSubscriptionAsync(device);
                    break;
                case WebPushResult.Permanent:
                    permanent++;
                    break;
                default:
                    transient++;
                    break;
            }
        }

        if (sent > 0)
        {
            return new Outcome(NotificationPushStatus.Sent, null);
        }

        if (transient > 0)
        {
            return DecideAfterTransientFailure(notification);
        }

        return permanent > 0
            ? new Outcome(NotificationPushStatus.Failed, null)
            : new Outcome(NotificationPushStatus.Skipped, null);
    }

    /// <summary>Apaga a assinatura só se ainda for a mesma (Id e chaves): uma renovação concorrente não é perdida.</summary>
    private async Task DeleteSubscriptionAsync(PushSubscription device)
    {
        try
        {
            await dbContext.Set<PushSubscription>()
                .Where(row => row.Id == device.Id && row.P256dh == device.P256dh && row.Auth == device.Auth)
                .ExecuteDeleteAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "Não foi possível apagar uma assinatura de push inválida ({ExceptionType}).",
                exception.GetType().Name);
        }
    }

    private Outcome DecideAfterTransientFailure(Notification notification)
    {
        if (notification.PushAttempts >= MaxAttempts)
        {
            return new Outcome(NotificationPushStatus.Failed, null);
        }

        var delay = RetryDelays[Math.Clamp(notification.PushAttempts - 1, 0, RetryDelays.Length - 1)];

        return new Outcome(NotificationPushStatus.Pending, timeProvider.GetUtcNow() + delay);
    }

    private async Task PersistAsync(Notification notification, Outcome outcome, RoundCounts counts)
    {
        try
        {
            var sentAt = timeProvider.GetUtcNow();
            await dbContext.Set<Notification>()
                .Where(row => row.Id == notification.Id && row.PushStatus == NotificationPushStatus.Sending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.PushStatus, outcome.Status)
                        .SetProperty(row => row.PushNextAttemptAt, outcome.NextAttemptAt)
                        .SetProperty(
                            row => row.PushSentAt,
                            outcome.Status == NotificationPushStatus.Sent ? sentAt : (DateTimeOffset?)null),
                    CancellationToken.None);

            counts.Add(outcome.Status);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Não foi possível gravar o resultado do push da notificação {NotificationId} ({Type}) ({ExceptionType}); o item será tratado como órfão.",
                notification.Id,
                notification.Type,
                exception.GetType().Name);
        }
    }

    private readonly record struct Outcome(NotificationPushStatus Status, DateTimeOffset? NextAttemptAt);

    private sealed class RoundCounts
    {
        public int Sent { get; private set; }

        public int Retry { get; private set; }

        public int Failed { get; private set; }

        public int Skipped { get; private set; }

        public void Add(NotificationPushStatus status)
        {
            switch (status)
            {
                case NotificationPushStatus.Sent:
                    Sent++;
                    break;
                case NotificationPushStatus.Pending:
                    Retry++;
                    break;
                case NotificationPushStatus.Failed:
                    Failed++;
                    break;
                case NotificationPushStatus.Skipped:
                    Skipped++;
                    break;
            }
        }
    }

    private sealed class ClaimedRow
    {
        public Guid Id { get; set; }

        public Guid UserId { get; set; }

        public string Type { get; set; } = string.Empty;

        public string PayloadJson { get; set; } = "{}";

        public DateTimeOffset CreatedAt { get; set; }

        public short PushAttempts { get; set; }
    }
}
