namespace Fecha11.Shared.Contracts.Notifications;

/// <summary>Chaves conhecidas de <see cref="NotificationRequest.Data"/>.</summary>
public static class NotificationDataKeys
{
    /// <summary>
    /// Quantidade de datas afetadas por uma operação de série. Sua presença
    /// marca a notificação como de série (link sem <c>occurrenceId</c>).
    /// </summary>
    public const string OccurrenceCount = "occurrenceCount";

    /// <summary>
    /// Id do emblema conquistado (<see cref="NotificationTypes.BadgeUnlocked"/> com um só emblema); o nome é
    /// resolvido na leitura pelo catálogo (spec 0023), nunca gravado.
    /// </summary>
    public const string BadgeId = "badgeId";

    /// <summary>
    /// Quantos emblemas foram conquistados de uma vez (só quando são mais de um; então não há
    /// <see cref="BadgeId"/>).
    /// </summary>
    public const string BadgeCount = "badgeCount";

    /// <summary>
    /// Id do grupo (<see cref="NotificationTypes.GroupInvited"/> e <see cref="NotificationTypes.GroupInviteAccepted"/>);
    /// o nome é resolvido na leitura por <c>IGroupNameLookup</c> (spec 0024), nunca gravado.
    /// </summary>
    public const string GroupId = "groupId";

    /// <summary>Id da conversa de uma mensagem direta (spec 0027); só monta o link, nunca é exposto cru.</summary>
    public const string ConversationId = "conversationId";

    /// <summary>
    /// Situação da reserva criada pelo convite de grupo (<c>Confirmed</c> ou <c>Pending</c>; spec 0025), só para o texto
    /// "pendente de aprovação". Fato não pessoal.
    /// </summary>
    public const string ReservationStatus = "reservationStatus";

    public const string ReservationStatusPending = "Pending";

    public const string ReservationStatusConfirmed = "Confirmed";
}
