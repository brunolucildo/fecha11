namespace Fecha11.Modules.Notifications.Domain;

/// <summary>
/// Estado do canal de e-mail de uma <see cref="Notification"/> (spec 0019,
/// outbox). <see cref="None"/> é o legado: linhas anteriores à spec nunca viram
/// <see cref="Pending"/>, então nenhum e-mail retroativo é enviado.
/// </summary>
public enum NotificationEmailStatus : short
{
    None = 0,
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Skipped = 4,
    Failed = 5,
}
