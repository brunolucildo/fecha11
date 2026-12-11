namespace Fecha11.Shared.Contracts.Notifications;

/// <summary>Chaves conhecidas de <see cref="NotificationRequest.Data"/>.</summary>
public static class NotificationDataKeys
{
    /// <summary>
    /// Quantidade de datas afetadas por uma operação de série. Sua presença
    /// marca a notificação como de série (link sem <c>occurrenceId</c>).
    /// </summary>
    public const string OccurrenceCount = "occurrenceCount";
}
