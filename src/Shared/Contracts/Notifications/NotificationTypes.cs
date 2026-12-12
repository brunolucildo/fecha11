namespace Fecha11.Shared.Contracts.Notifications;

/// <summary>
/// Tipos de notificação in-app (spec 0018). Strings livres, não enum: novos
/// canais/tipos entram sem migration. Notifications desconhecidas são
/// renderizadas com texto genérico.
/// </summary>
public static class NotificationTypes
{
    public const string ReservationRequested = "ReservationRequested";
    public const string ReservationApproved = "ReservationApproved";
    public const string ReservationRejected = "ReservationRejected";
    public const string ReservationCancelledByParticipant = "ReservationCancelledByParticipant";
    public const string ReservationRemoved = "ReservationRemoved";
    public const string MatchUpdated = "MatchUpdated";
    public const string MatchCancelled = "MatchCancelled";
    public const string MatchReminder = "MatchReminder";
    public const string WaitlistInvited = "WaitlistInvited";

    /// <summary>Emblema(s) conquistado(s) ao abrir o perfil (spec 0023). Sem partida; o link é <c>/perfil</c>.</summary>
    public const string BadgeUnlocked = "BadgeUnlocked";
}
