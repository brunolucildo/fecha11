using System.Text.Json;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>
/// Implementação de <see cref="INotificationPublisher"/> (spec 0018). Só
/// adiciona ao <see cref="DbContext"/> compartilhado; não salva, para entrar na
/// mesma transação do evento de negócio. O payload guarda só ids e as chaves de
/// <see cref="NotificationRequest.Data"/>, nunca nomes.
/// </summary>
public sealed class NotificationPublisher(DbContext dbContext, TimeProvider timeProvider) : INotificationPublisher
{
    /// <summary>Tipos sem e-mail (só feed e push): a linha já nasce <c>Skipped</c>, sem depender de o job ignorá-la.</summary>
    private static readonly HashSet<string> NoEmailTypes = [NotificationTypes.MatchChatMessages, NotificationTypes.DirectMessage, NotificationTypes.SubscriptionPaymentFailed];

    public void Publish(NotificationRequest request)
    {
        if (request.ActorUserId is { } actor && actor == request.RecipientUserId)
        {
            return;
        }

        var payload = new Dictionary<string, string>(request.Data ?? new Dictionary<string, string>());
        SetOrRemove(payload, NotificationPayload.MatchId, request.MatchId);
        SetOrRemove(payload, NotificationPayload.OccurrenceId, request.OccurrenceId);
        SetOrRemove(payload, NotificationPayload.ActorUserId, request.ActorUserId);

        var payloadJson = JsonSerializer.Serialize(payload);

        if (IsPendingDuplicate(request) || HasDedupeKey(request))
        {
            return;
        }

        dbContext.Set<Notification>().Add(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = request.RecipientUserId,
            Type = request.Type,
            PayloadJson = payloadJson,
            DedupeKey = request.DedupeKey,
            CreatedAt = timeProvider.GetUtcNow(),
            EmailStatus = NoEmailTypes.Contains(request.Type) ? NotificationEmailStatus.Skipped : NotificationEmailStatus.Pending,
            PushStatus = NotificationPushStatus.Pending,
        });
    }

    private bool IsPendingDuplicate(NotificationRequest request) =>
        dbContext.ChangeTracker.Entries<Notification>()
            .Where(entry => entry.State == EntityState.Added
                && entry.Entity.UserId == request.RecipientUserId
                && entry.Entity.Type == request.Type)
            .Any(entry =>
            {
                var existing = NotificationPayload.Parse(entry.Entity.PayloadJson);
                return existing.GetValueOrDefault(NotificationPayload.MatchId) == request.MatchId?.ToString()
                    && existing.GetValueOrDefault(NotificationPayload.OccurrenceId) == request.OccurrenceId?.ToString()
                    && existing.GetValueOrDefault(NotificationDataKeys.GroupId) == request.Data?.GetValueOrDefault(NotificationDataKeys.GroupId)
                    && existing.GetValueOrDefault(NotificationDataKeys.ConversationId) == request.Data?.GetValueOrDefault(NotificationDataKeys.ConversationId);
            });

    /// <summary>
    /// Chave de deduplicação já usada (no banco ou na mesma unidade de trabalho): o pedido é ignorado, o que
    /// também evita a violação do índice único parcial <c>(UserId, Type, DedupeKey)</c>.
    /// </summary>
    private bool HasDedupeKey(NotificationRequest request)
    {
        if (request.DedupeKey is not { } key)
        {
            return false;
        }

        return dbContext.ChangeTracker.Entries<Notification>().Any(entry =>
                entry.State == EntityState.Added
                && entry.Entity.UserId == request.RecipientUserId
                && entry.Entity.Type == request.Type
                && entry.Entity.DedupeKey == key)
            || dbContext.Set<Notification>().AsNoTracking().Any(notification =>
                notification.UserId == request.RecipientUserId
                && notification.Type == request.Type
                && notification.DedupeKey == key);
    }

    private static void SetOrRemove(Dictionary<string, string> payload, string key, Guid? value)
    {
        if (value is { } id)
        {
            payload[key] = id.ToString();
        }
        else
        {
            payload.Remove(key);
        }
    }
}
