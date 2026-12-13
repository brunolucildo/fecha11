using System.Globalization;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Achievements;
using Fecha11.Shared.Contracts.Groups;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>
/// Dados já resolvidos de uma notificação, compartilhados pelos dois canais
/// (feed in-app e e-mail): o <see cref="Actor"/> sempre tem valor (com
/// fallback), <see cref="MatchName"/> e <see cref="StartsAt"/> são <c>null</c>
/// quando a ocorrência não existe mais, e <see cref="Link"/> é relativo
/// (<c>null</c> para tipo desconhecido ou sem partida). <see cref="BadgeName"/> e
/// <see cref="BadgeCount"/> só valem para <c>BadgeUnlocked</c> (spec 0023): o nome
/// vem do catálogo na leitura (<c>null</c> para id desconhecido) e a contagem é
/// maior que 1 quando vários emblemas foram conquistados de uma vez.
/// </summary>
public sealed record ResolvedNotification(
    Notification Notification,
    string Actor,
    string? MatchName,
    bool IsSeries,
    int SeriesDateCount,
    string? Link,
    DateTimeOffset? StartsAt,
    string? BadgeName = null,
    int BadgeCount = 0,
    string? GroupName = null,
    bool PendingApproval = false);

/// <summary>
/// Resolve em lote (uma consulta de nomes e uma de ocorrências por chamada, sem
/// N+1) os dados necessários para renderizar notificações e monta o link
/// relativo. Fonte única para o feed in-app (spec 0018) e para o e-mail
/// (spec 0019), para os dois canais nunca divergirem.
/// </summary>
public sealed class NotificationContentResolver(
    IUserDisplayNameLookup userDisplayNameLookup,
    IOccurrenceSummaryLookup occurrenceSummaryLookup,
    IBadgeCatalogLookup badgeCatalogLookup,
    IGroupNameLookup groupNameLookup)
{
    private const string ActorFallback = "Participante";
    private const string BadgesLink = "/perfil";
    private const string GroupsLink = "/grupos";
    private const string MessagesLink = "/mensagens";
    private const string SubscriptionLink = "/assinatura";

    public async Task<IReadOnlyList<ResolvedNotification>> ResolveAsync(
        IReadOnlyList<Notification> notifications,
        CancellationToken cancellationToken)
    {
        if (notifications.Count == 0)
        {
            return [];
        }

        var payloads = notifications.Select(notification => NotificationPayload.Parse(notification.PayloadJson)).ToList();

        var actorIds = payloads
            .Select(payload => NotificationPayload.GetGuid(payload, NotificationPayload.ActorUserId))
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var occurrenceIds = payloads
            .Select(payload => NotificationPayload.GetGuid(payload, NotificationPayload.OccurrenceId))
            .OfType<Guid>()
            .Distinct()
            .ToList();

        var groupIds = payloads
            .Select(payload => NotificationPayload.GetGuid(payload, NotificationDataKeys.GroupId))
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var groupNames = groupIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await groupNameLookup.GetNamesAsync(groupIds, cancellationToken);

        var names = actorIds.Count == 0
            ? new Dictionary<Guid, string?>()
            : await userDisplayNameLookup.GetDisplayNamesAsync(actorIds, cancellationToken);
        var summaries = occurrenceIds.Count == 0
            ? new Dictionary<Guid, OccurrenceSummary>()
            : await occurrenceSummaryLookup.GetAsync(occurrenceIds, cancellationToken);

        var resolved = new List<ResolvedNotification>(notifications.Count);
        for (var index = 0; index < notifications.Count; index++)
        {
            var notification = notifications[index];
            var payload = payloads[index];

            var actorId = NotificationPayload.GetGuid(payload, NotificationPayload.ActorUserId);
            var occurrenceId = NotificationPayload.GetGuid(payload, NotificationPayload.OccurrenceId);
            OccurrenceSummary? summary = null;
            if (occurrenceId is { } id)
            {
                summaries.TryGetValue(id, out summary);
            }

            var actor = actorId is { } actorKey && names.GetValueOrDefault(actorKey) is { Length: > 0 } name
                ? name
                : ActorFallback;
            var matchId = NotificationPayload.GetGuid(payload, NotificationPayload.MatchId) ?? summary?.MatchId;
            var isSeries = payload.ContainsKey(NotificationDataKeys.OccurrenceCount);
            var groupId = NotificationPayload.GetGuid(payload, NotificationDataKeys.GroupId);
            var groupName = groupId is { } gid ? groupNames.GetValueOrDefault(gid) : null;

            resolved.Add(new ResolvedNotification(
                notification,
                actor,
                summary?.Name,
                isSeries,
                isSeries ? ParseSeriesDateCount(payload) : 0,
                BuildLink(
                    notification.Type,
                    matchId,
                    isSeries ? null : occurrenceId,
                    groupName is null ? null : groupId,
                    NotificationPayload.GetGuid(payload, NotificationDataKeys.ConversationId)),
                summary?.StartsAt,
                payload.TryGetValue(NotificationDataKeys.BadgeId, out var badgeId) ? badgeCatalogLookup.GetName(badgeId) : null,
                ParseCount(payload, NotificationDataKeys.BadgeCount),
                groupName,
                payload.GetValueOrDefault(NotificationDataKeys.ReservationStatus) == NotificationDataKeys.ReservationStatusPending));
        }

        return resolved;
    }

    private static int ParseSeriesDateCount(IReadOnlyDictionary<string, string> payload) =>
        ParseCount(payload, NotificationDataKeys.OccurrenceCount);

    private static int ParseCount(IReadOnlyDictionary<string, string> payload, string key) =>
        payload.TryGetValue(key, out var raw)
        && int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

    private static bool IsKnownType(string type) => type is
        NotificationTypes.ReservationRequested
        or NotificationTypes.ReservationApproved
        or NotificationTypes.ReservationRejected
        or NotificationTypes.ReservationCancelledByParticipant
        or NotificationTypes.ReservationRemoved
        or NotificationTypes.MatchUpdated
        or NotificationTypes.MatchCancelled
        or NotificationTypes.MatchReminder
        or NotificationTypes.WaitlistInvited
        or NotificationTypes.MatchGroupInvited
        or NotificationTypes.MatchChatMessages;

    private static string? BuildLink(string type, Guid? matchId, Guid? occurrenceId, Guid? existingGroupId, Guid? conversationId)
    {
        if (type == NotificationTypes.DirectMessage)
        {
            return conversationId is { } conversation ? $"{MessagesLink}/{conversation}" : MessagesLink;
        }

        if (type == NotificationTypes.SubscriptionPaymentFailed)
        {
            return SubscriptionLink;
        }

        if (type == NotificationTypes.BadgeUnlocked)
        {
            return BadgesLink;
        }

        if (type == NotificationTypes.GroupInvited)
        {
            return GroupsLink;
        }

        if (type == NotificationTypes.GroupInviteAccepted)
        {
            // Grupo excluído depois do aviso: cai na lista em vez de um link quebrado.
            return existingGroupId is { } group ? $"{GroupsLink}/{group}" : GroupsLink;
        }

        if (matchId is not { } match || !IsKnownType(type))
        {
            return null;
        }

        var link = $"/matches/{match}";
        if (occurrenceId is { } occurrence)
        {
            link += $"?occurrenceId={occurrence}";
        }

        return type switch
        {
            NotificationTypes.ReservationRequested => link + "#pedidos",
            NotificationTypes.MatchChatMessages => link + "#chat",
            _ => link,
        };
    }
}
