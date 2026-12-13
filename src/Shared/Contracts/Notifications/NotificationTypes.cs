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

    /// <summary>Convite para um grupo de amigos (spec 0024); destinatário é o convidado, ator é o criador. Link <c>/grupos</c>.</summary>
    public const string GroupInvited = "GroupInvited";

    /// <summary>
    /// Organizador convidou o grupo do destinatário para uma partida (spec 0025); a reserva já foi criada em nome
    /// dele (<c>Confirmed</c> ou <c>Pending</c>, ver <see cref="NotificationDataKeys.ReservationStatus"/>). Link da partida.
    /// </summary>
    public const string MatchGroupInvited = "MatchGroupInvited";

    /// <summary>Convidado aceitou o convite (spec 0024); destinatário é o criador, ator é o convidado. Link <c>/grupos/{id}</c>.</summary>
    public const string GroupInviteAccepted = "GroupInviteAccepted";

    /// <summary>
    /// Aviso agregado de mensagens novas no chat da ocorrência (spec 0026): um por destinatário até ele abrir o
    /// chat. Só feed e push (sem e-mail); nunca carrega nome do autor nem texto.
    /// </summary>
    public const string MatchChatMessages = "MatchChatMessages";

    /// <summary>
    /// Aviso agregado de mensagem direta nova (spec 0027): um por conversa e destinatário até ele abrir a
    /// conversa. Só feed e push (sem e-mail); ator = autor; nunca carrega o texto da mensagem.
    /// </summary>
    public const string DirectMessage = "DirectMessage";

    /// <summary>
    /// A assinatura do organizador acabou por falha de pagamento (spec 0029): só feed e push (sem e-mail),
    /// sem ator nem partida; <c>DedupeKey</c> evita aviso repetido do mesmo fim de período.
    /// </summary>
    public const string SubscriptionPaymentFailed = "SubscriptionPaymentFailed";
}
