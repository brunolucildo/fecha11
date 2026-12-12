using System.Text.Json;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>
/// Job recorrente (spec 0018, R7) que avisa os confirmados, organizador
/// incluído, das ocorrências que começam dentro da antecedência
/// (<c>Notifications:ReminderLeadHours</c>, padrão 3). Idempotente no banco:
/// cada ocorrência grava em autocommit, por SQL cru, com <c>ON CONFLICT DO
/// NOTHING</c> no índice único parcial (usuário, tipo, ocorrência), então dois
/// servidores ou retries nunca duplicam. Sem trava de ocorrência: o pior caso é
/// um lembrete extra a quem cancelou entre a leitura e o commit.
/// </summary>
[AutomaticRetry(Attempts = 3)]
public sealed class SendMatchRemindersJob(
    DbContext dbContext,
    IOccurrenceScheduleLookup scheduleLookup,
    IOccurrenceRecipientsLookup recipientsLookup,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<SendMatchRemindersJob> logger)
{
    private const int DefaultLeadHours = 3;

    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var leadHours = configuration.GetValue("Notifications:ReminderLeadHours", DefaultLeadHours);

        logger.LogInformation("SendMatchRemindersJob iniciado (antecedência de {LeadHours} h).", leadHours);

        try
        {
            var occurrences = await scheduleLookup.GetStartingBetweenAsync(now, now.AddHours(leadHours), cancellationToken);

            var recipients = (await recipientsLookup.GetRecipientsAsync(
                    occurrences.Select(o => o.OccurrenceId).ToList(),
                    [ActiveReservationStatus.Confirmed],
                    cancellationToken))
                .ToLookup(r => r.OccurrenceId, r => r.UserId);

            var inserted = 0;
            foreach (var occurrence in occurrences)
            {
                var userIds = recipients[occurrence.OccurrenceId].Distinct().ToArray();
                if (userIds.Length == 0)
                {
                    continue;
                }

                inserted += await InsertRemindersAsync(occurrence, userIds, now, cancellationToken);
            }

            logger.LogInformation(
                "SendMatchRemindersJob concluído: {OccurrenceCount} ocorrências na janela, {InsertedCount} lembretes criados.",
                occurrences.Count,
                inserted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "SendMatchRemindersJob falhou.");
            throw;
        }
    }

    private async Task<int> InsertRemindersAsync(
        OccurrenceScheduleItem occurrence,
        Guid[] userIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [NotificationPayload.MatchId] = occurrence.MatchId.ToString(),
            [NotificationPayload.OccurrenceId] = occurrence.OccurrenceId.ToString(),
        });
        var dedupeKey = occurrence.OccurrenceId.ToString();
        var type = NotificationTypes.MatchReminder;

        return await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "Notifications" ("Id", "UserId", "Type", "PayloadJson", "DedupeKey", "ReadAt", "CreatedAt", "EmailStatus", "PushStatus")
            SELECT gen_random_uuid(), u, {type}, {payload}::jsonb, {dedupeKey}, NULL, {now}, 1, 1
            FROM unnest({userIds}::uuid[]) AS u
            ON CONFLICT ("UserId", "Type", "DedupeKey") WHERE "DedupeKey" IS NOT NULL DO NOTHING
            """,
            cancellationToken);
    }
}
