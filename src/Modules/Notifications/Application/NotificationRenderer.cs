using System.Globalization;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Texto (pt-BR) e link relativo de uma notificação, renderizados na leitura.</summary>
public sealed record RenderedNotification(Guid Id, string Type, string Text, string? Link, DateTimeOffset CreatedAt, bool IsRead);

/// <summary>
/// Renderiza notificações na leitura (spec 0018): resolve nomes e dados da
/// ocorrência em lote (uma consulta de cada por página, sem N+1), com
/// fallbacks para usuário/ocorrência ausentes. O payload bruto nunca é exposto.
/// </summary>
public sealed class NotificationRenderer(
    IUserDisplayNameLookup userDisplayNameLookup,
    IOccurrenceSummaryLookup occurrenceSummaryLookup)
{
    private const string ActorFallback = "Participante";
    private const string MatchFallback = "uma partida";
    private const string GenericText = "Você tem uma nova notificação";

    public async Task<IReadOnlyList<RenderedNotification>> RenderAsync(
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

        var names = actorIds.Count == 0
            ? new Dictionary<Guid, string?>()
            : await userDisplayNameLookup.GetDisplayNamesAsync(actorIds, cancellationToken);
        var summaries = occurrenceIds.Count == 0
            ? new Dictionary<Guid, OccurrenceSummary>()
            : await occurrenceSummaryLookup.GetAsync(occurrenceIds, cancellationToken);

        var rendered = new List<RenderedNotification>(notifications.Count);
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

            rendered.Add(new RenderedNotification(
                notification.Id,
                notification.Type,
                BuildText(notification.Type, actor, summary?.Name, isSeries, payload),
                BuildLink(notification.Type, matchId, isSeries ? null : occurrenceId),
                notification.CreatedAt,
                notification.ReadAt is not null));
        }

        return rendered;
    }

    private static string BuildText(
        string type,
        string actor,
        string? matchName,
        bool isSeries,
        IReadOnlyDictionary<string, string> payload)
    {
        var match = matchName ?? MatchFallback;

        return type switch
        {
            NotificationTypes.ReservationRequested => $"{actor} pediu vaga em {match}",
            NotificationTypes.ReservationApproved => $"Sua vaga em {match} foi confirmada",
            NotificationTypes.ReservationRejected => $"Seu pedido de vaga em {match} não foi aceito",
            NotificationTypes.ReservationCancelledByParticipant => $"{actor} cancelou a vaga em {match}",
            NotificationTypes.ReservationRemoved => $"Você foi removido de {match}",
            NotificationTypes.MatchUpdated => matchName is null
                ? "Uma partida em que você está foi atualizada"
                : $"A partida {matchName} foi atualizada",
            NotificationTypes.MatchCancelled => BuildCancelledText(matchName, isSeries, payload),
            NotificationTypes.MatchReminder => $"{Capitalize(match)} começa em breve",
            NotificationTypes.WaitlistInvited => $"Abriu vaga em {match}: você foi convidado",
            _ => GenericText,
        };
    }

    private static string BuildCancelledText(string? matchName, bool isSeries, IReadOnlyDictionary<string, string> payload)
    {
        if (!isSeries)
        {
            return matchName is null ? "Uma partida em que você está foi cancelada" : $"A partida {matchName} foi cancelada";
        }

        var count = payload.TryGetValue(NotificationDataKeys.OccurrenceCount, out var raw)
            && int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
        var dates = count > 0 ? $" ({count} {(count == 1 ? "data" : "datas")})" : string.Empty;

        return matchName is null
            ? $"Uma série de partidas foi cancelada{dates}"
            : $"A série de {matchName} foi cancelada{dates}";
    }

    private static bool IsKnownType(string type) => type is
        NotificationTypes.ReservationRequested
        or NotificationTypes.ReservationApproved
        or NotificationTypes.ReservationRejected
        or NotificationTypes.ReservationCancelledByParticipant
        or NotificationTypes.ReservationRemoved
        or NotificationTypes.MatchUpdated
        or NotificationTypes.MatchCancelled
        or NotificationTypes.MatchReminder
        or NotificationTypes.WaitlistInvited;

    private static string? BuildLink(string type, Guid? matchId, Guid? occurrenceId)
    {
        if (matchId is not { } match || !IsKnownType(type))
        {
            return null;
        }

        var link = $"/matches/{match}";
        if (occurrenceId is { } occurrence)
        {
            link += $"?occurrenceId={occurrence}";
        }

        return type == NotificationTypes.ReservationRequested ? link + "#pedidos" : link;
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.GetCultureInfo("pt-BR")) + text[1..];
}
