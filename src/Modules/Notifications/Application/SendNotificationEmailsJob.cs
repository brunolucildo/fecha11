using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.EmailSending;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>
/// Job recorrente (spec 0019) que envia por e-mail as notificações em
/// <see cref="NotificationEmailStatus.Pending"/> (outbox na própria
/// <see cref="Notification"/>). Cada rodada: (a) passa para
/// <see cref="NotificationEmailStatus.Failed"/> os itens órfãos em
/// <see cref="NotificationEmailStatus.Sending"/> há mais de 15 min (at-most-once:
/// um e-mail perdido é preferível a um duplicado); (b) descarta como
/// <see cref="NotificationEmailStatus.Skipped"/> os pendentes velhos demais
/// (<c>Notifications:EmailMaxAgeHours</c>, padrão 24) e lembretes de ocorrência já
/// iniciada; (c) reivindica um lote pequeno (<c>Notifications:EmailBatchSize</c>,
/// padrão 20) com um único comando atômico <c>FOR UPDATE SKIP LOCKED</c>, em
/// autocommit, sem transação aberta durante o envio; (d) envia item a item, cada
/// um isolado, gravando o resultado com guarda de estado. Falha transitória volta
/// a <see cref="NotificationEmailStatus.Pending"/> com espera crescente até 3
/// tentativas. Nunca registra e-mail, assunto, corpo nem resposta do provedor.
/// </summary>
[AutomaticRetry(Attempts = 0)]
public sealed class SendNotificationEmailsJob(
    DbContext dbContext,
    NotificationEmailRenderer renderer,
    IUserEmailLookup userEmailLookup,
    IOccurrenceSummaryLookup occurrenceSummaryLookup,
    INotificationEmailSender sender,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<SendNotificationEmailsJob> logger)
{
    private const int DefaultBatchSize = 20;
    private const int DefaultMaxAgeHours = 24;
    private const int MaxAttempts = 3;
    private const int ReminderCheckLimit = 200;
    private static readonly TimeSpan OrphanAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5)];

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, configuration.GetValue("Notifications:EmailBatchSize", DefaultBatchSize));
        var maxAge = TimeSpan.FromHours(Math.Max(1, configuration.GetValue("Notifications:EmailMaxAgeHours", DefaultMaxAgeHours)));

        try
        {
            var now = timeProvider.GetUtcNow();

            var orphans = await FailOrphansAsync(now, cancellationToken);
            var expired = await SkipExpiredAsync(now, maxAge, cancellationToken);
            var claimed = await ClaimAsync(now, batchSize, cancellationToken);

            var counts = new RoundCounts();
            if (claimed.Count > 0)
            {
                await ProcessAsync(claimed, counts, cancellationToken);
            }

            if (orphans > 0)
            {
                logger.LogWarning(
                    "SendNotificationEmailsJob: {OrphanCount} e-mails presos em Sending há mais de 15 min foram marcados como Failed.",
                    orphans);
            }

            logger.LogInformation(
                "SendNotificationEmailsJob concluído: {ClaimedCount} reivindicados, {SentCount} enviados, {RetryCount} para nova tentativa, {FailedCount} falhos, {SkippedCount} ignorados, {OrphanCount} órfãos, {ExpiredCount} expirados.",
                claimed.Count,
                counts.Sent,
                counts.Retry,
                counts.Failed,
                counts.Skipped,
                orphans,
                expired);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "SendNotificationEmailsJob falhou.");
            throw;
        }
    }

    private Task<int> FailOrphansAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limit = now - OrphanAfter;

        return dbContext.Set<Notification>()
            .Where(notification => notification.EmailStatus == NotificationEmailStatus.Sending
                && notification.EmailClaimedAt < limit)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.EmailStatus, NotificationEmailStatus.Failed),
                cancellationToken);
    }

    /// <summary>
    /// Ignora pendentes velhos demais e lembretes de ocorrência que já começou
    /// (o aviso perdeu o sentido). O início vem de <see cref="OccurrenceSummary.StartsAt"/>.
    /// </summary>
    private async Task<int> SkipExpiredAsync(DateTimeOffset now, TimeSpan maxAge, CancellationToken cancellationToken)
    {
        var oldest = now - maxAge;
        var skipped = await dbContext.Set<Notification>()
            .Where(notification => notification.EmailStatus == NotificationEmailStatus.Pending
                && notification.CreatedAt < oldest)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.EmailStatus, NotificationEmailStatus.Skipped),
                cancellationToken);

        var reminders = await dbContext.Set<Notification>()
            .AsNoTracking()
            .Where(notification => notification.EmailStatus == NotificationEmailStatus.Pending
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
                && notification.EmailStatus == NotificationEmailStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.EmailStatus, NotificationEmailStatus.Skipped),
                cancellationToken);
    }

    /// <summary>
    /// Reivindica o lote num único comando atômico (autocommit, sem transação
    /// aberta depois): dois servidores nunca pegam o mesmo item.
    /// </summary>
    private async Task<IReadOnlyList<Notification>> ClaimAsync(
        DateTimeOffset now,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<ClaimedRow>(
                $"""
                WITH c AS (
                    SELECT "Id" FROM "Notifications"
                    WHERE "EmailStatus" = 1 AND ("EmailNextAttemptAt" IS NULL OR "EmailNextAttemptAt" <= {now})
                    ORDER BY "CreatedAt"
                    LIMIT {batchSize}
                    FOR UPDATE SKIP LOCKED)
                UPDATE "Notifications" AS n
                SET "EmailStatus" = 2, "EmailAttempts" = n."EmailAttempts" + 1, "EmailClaimedAt" = {now}
                FROM c
                WHERE n."Id" = c."Id"
                RETURNING n."Id", n."UserId", n."Type", n."PayloadJson"::text AS "PayloadJson", n."CreatedAt", n."EmailAttempts"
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
                EmailAttempts = row.EmailAttempts,
                EmailStatus = NotificationEmailStatus.Sending,
            })
            .ToList();
    }

    private async Task ProcessAsync(IReadOnlyList<Notification> claimed, RoundCounts counts, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, string?> emails;
        IReadOnlyList<RenderedNotificationEmail?> rendered;
        try
        {
            emails = await userEmailLookup.GetDeliverableEmailsAsync(
                claimed.Select(notification => notification.UserId).Distinct().ToList(),
                cancellationToken);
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
                "SendNotificationEmailsJob: falha ao preparar o lote ({ExceptionType}); itens voltam para nova tentativa.",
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
                outcome = await SendOneAsync(
                    notification,
                    emails.GetValueOrDefault(notification.UserId),
                    rendered[index],
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // O item em voo fica em Sending (órfão, at-most-once); só os ainda não tentados são devolvidos.
                await ReleaseUnattemptedAsync(claimed, index + 1);
                throw;
            }

            await PersistAsync(notification, outcome, counts);
        }
    }

    /// <summary>
    /// No desligamento, devolve a <c>Pending</c> os itens reivindicados que nem
    /// chegaram a ser tentados (tentativa estornada, sem espera), para não virarem órfãos.
    /// </summary>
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
                .Where(row => ids.Contains(row.Id) && row.EmailStatus == NotificationEmailStatus.Sending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.EmailStatus, NotificationEmailStatus.Pending)
                        .SetProperty(row => row.EmailAttempts, row => (short)(row.EmailAttempts - 1))
                        .SetProperty(row => row.EmailNextAttemptAt, (DateTimeOffset?)null),
                    CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Não foi possível devolver {ItemCount} e-mails não tentados a Pending no desligamento ({ExceptionType}); ficarão como órfãos.",
                ids.Count,
                exception.GetType().Name);
        }
    }

    private async Task<Outcome> SendOneAsync(
        Notification notification,
        string? email,
        RenderedNotificationEmail? rendered,
        CancellationToken cancellationToken)
    {
        if (email is null || rendered is null)
        {
            logger.LogInformation(
                "E-mail da notificação {NotificationId} ({Type}) ignorado: {Reason}.",
                notification.Id,
                notification.Type,
                email is null ? "sem destinatário entregável" : "tipo sem template");
            return new Outcome(NotificationEmailStatus.Skipped, null);
        }

        try
        {
            await sender.SendAsync(email, rendered.Subject, rendered.HtmlBody, rendered.TextBody, cancellationToken);
            return new Outcome(NotificationEmailStatus.Sent, null);
        }
        catch (NotificationEmailSendException exception) when (exception.IsPermanent)
        {
            logger.LogWarning(
                "Falha permanente ao enviar o e-mail da notificação {NotificationId} ({Type}), tentativa {Attempt}.",
                notification.Id,
                notification.Type,
                notification.EmailAttempts);
            return new Outcome(NotificationEmailStatus.Failed, null);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Falha ao enviar o e-mail da notificação {NotificationId} ({Type}), tentativa {Attempt} ({ExceptionType}).",
                notification.Id,
                notification.Type,
                notification.EmailAttempts,
                exception.GetType().Name);
            return DecideAfterTransientFailure(notification);
        }
    }

    private Outcome DecideAfterTransientFailure(Notification notification)
    {
        if (notification.EmailAttempts >= MaxAttempts)
        {
            return new Outcome(NotificationEmailStatus.Failed, null);
        }

        var delay = RetryDelays[Math.Clamp(notification.EmailAttempts - 1, 0, RetryDelays.Length - 1)];

        return new Outcome(NotificationEmailStatus.Pending, timeProvider.GetUtcNow() + delay);
    }

    /// <summary>
    /// Grava o resultado com guarda <c>EmailStatus = Sending</c>. Sem o token do
    /// job: um e-mail já enviado precisa do registro mesmo no desligamento. Se a
    /// gravação falhar, o item fica em <c>Sending</c> e cai no tratamento de órfão.
    /// </summary>
    private async Task PersistAsync(Notification notification, Outcome outcome, RoundCounts counts)
    {
        try
        {
            var sentAt = timeProvider.GetUtcNow();
            await dbContext.Set<Notification>()
                .Where(row => row.Id == notification.Id && row.EmailStatus == NotificationEmailStatus.Sending)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.EmailStatus, outcome.Status)
                        .SetProperty(row => row.EmailNextAttemptAt, outcome.NextAttemptAt)
                        .SetProperty(
                            row => row.EmailSentAt,
                            outcome.Status == NotificationEmailStatus.Sent ? sentAt : (DateTimeOffset?)null),
                    CancellationToken.None);

            counts.Add(outcome.Status);
        }
        catch (Exception exception)
        {
            logger.LogError(
                "Não foi possível gravar o resultado do e-mail da notificação {NotificationId} ({Type}) ({ExceptionType}); o item será tratado como órfão.",
                notification.Id,
                notification.Type,
                exception.GetType().Name);
        }
    }

    private readonly record struct Outcome(NotificationEmailStatus Status, DateTimeOffset? NextAttemptAt);

    private sealed class RoundCounts
    {
        public int Sent { get; private set; }

        public int Retry { get; private set; }

        public int Failed { get; private set; }

        public int Skipped { get; private set; }

        public void Add(NotificationEmailStatus status)
        {
            switch (status)
            {
                case NotificationEmailStatus.Sent:
                    Sent++;
                    break;
                case NotificationEmailStatus.Pending:
                    Retry++;
                    break;
                case NotificationEmailStatus.Failed:
                    Failed++;
                    break;
                case NotificationEmailStatus.Skipped:
                    Skipped++;
                    break;
            }
        }
    }

    /// <summary>Linha devolvida pelo <c>RETURNING</c> da reivindicação.</summary>
    private sealed class ClaimedRow
    {
        public Guid Id { get; set; }

        public Guid UserId { get; set; }

        public string Type { get; set; } = string.Empty;

        public string PayloadJson { get; set; } = "{}";

        public DateTimeOffset CreatedAt { get; set; }

        public short EmailAttempts { get; set; }
    }
}
