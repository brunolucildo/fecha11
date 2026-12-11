using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Publicação das notificações de partida (spec 0018, R5/R6): uma consulta de
/// destinatários em lote (chamar sob a trava das ocorrências) e uma notificação
/// por usuário por operação, sem o organizador. O <c>SaveChanges</c> é do
/// chamador, na mesma transação.
/// </summary>
internal static class MatchNotifications
{
    public static readonly IReadOnlyCollection<ActiveReservationStatus> ConfirmedOnly =
        [ActiveReservationStatus.Confirmed];

    public static readonly IReadOnlyCollection<ActiveReservationStatus> ConfirmedAndPending =
        [ActiveReservationStatus.Confirmed, ActiveReservationStatus.Pending];

    /// <summary>
    /// Notifica cada usuário com reserva nos <paramref name="statuses"/> das
    /// ocorrências. A ocorrência representante é a primeira de
    /// <paramref name="occurrenceIds"/> (já ordenada); com
    /// <paramref name="includeCount"/> a notificação é de série: leva o total de
    /// datas e o link não aponta uma data.
    /// </summary>
    public static async Task PublishAsync(
        IOccurrenceRecipientsLookup recipientsLookup,
        INotificationPublisher publisher,
        string type,
        Guid organizerId,
        Guid matchId,
        IReadOnlyList<Guid> occurrenceIds,
        IReadOnlyCollection<ActiveReservationStatus> statuses,
        bool includeCount,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0)
        {
            return;
        }

        var recipients = await recipientsLookup.GetRecipientsAsync(occurrenceIds, statuses, cancellationToken);

        IReadOnlyDictionary<string, string>? data = includeCount
            ? new Dictionary<string, string>
            {
                [NotificationDataKeys.OccurrenceCount] = occurrenceIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }
            : null;

        foreach (var userId in recipients.Select(r => r.UserId).Where(id => id != organizerId).Distinct())
        {
            publisher.Publish(new NotificationRequest(type, userId, organizerId, matchId, occurrenceIds[0], data));
        }
    }
}
