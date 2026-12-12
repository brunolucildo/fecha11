namespace Fecha11.Modules.Notifications.Domain;

/// <summary>
/// Estado do canal de push de uma <see cref="Notification"/> (spec 0020, outbox,
/// mesmo molde de <see cref="NotificationEmailStatus"/>). <see cref="None"/> é o
/// legado: linhas anteriores à spec nunca viram <see cref="Pending"/>, então
/// nenhum push retroativo é enviado.
/// </summary>
public enum NotificationPushStatus : short
{
    None = 0,
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Skipped = 4,
    Failed = 5,
}
