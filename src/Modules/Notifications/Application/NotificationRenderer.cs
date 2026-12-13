using System.Globalization;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Notifications;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Texto (pt-BR) e link relativo de uma notificação, renderizados na leitura.</summary>
public sealed record RenderedNotification(Guid Id, string Type, string Text, string? Link, DateTimeOffset CreatedAt, bool IsRead);

/// <summary>
/// Renderiza notificações na leitura (spec 0018): os dados (nomes, ocorrência,
/// link) vêm do <see cref="NotificationContentResolver"/>, compartilhado com o
/// e-mail, com fallbacks para usuário/ocorrência ausentes. O payload bruto
/// nunca é exposto.
/// </summary>
public sealed class NotificationRenderer(NotificationContentResolver resolver)
{
    private const string MatchFallback = "uma partida";
    private const string GroupFallback = "um grupo";
    private const string GenericText = "Você tem uma nova notificação";

    public async Task<IReadOnlyList<RenderedNotification>> RenderAsync(
        IReadOnlyList<Notification> notifications,
        CancellationToken cancellationToken)
    {
        var resolved = await resolver.ResolveAsync(notifications, cancellationToken);

        return resolved
            .Select(item => new RenderedNotification(
                item.Notification.Id,
                item.Notification.Type,
                BuildText(item),
                item.Link,
                item.Notification.CreatedAt,
                item.Notification.ReadAt is not null))
            .ToList();
    }

    private static string BuildText(ResolvedNotification item)
    {
        var match = item.MatchName ?? MatchFallback;
        var actor = item.Actor;

        return item.Notification.Type switch
        {
            NotificationTypes.ReservationRequested => $"{actor} pediu vaga em {match}",
            NotificationTypes.ReservationApproved => $"Sua vaga em {match} foi confirmada",
            NotificationTypes.ReservationRejected => $"Seu pedido de vaga em {match} não foi aceito",
            NotificationTypes.ReservationCancelledByParticipant => $"{actor} cancelou a vaga em {match}",
            NotificationTypes.ReservationRemoved => $"Você foi removido de {match}",
            NotificationTypes.MatchUpdated => item.MatchName is null
                ? "Uma partida em que você está foi atualizada"
                : $"A partida {item.MatchName} foi atualizada",
            NotificationTypes.MatchCancelled => BuildCancelledText(item),
            NotificationTypes.MatchReminder => $"{Capitalize(match)} começa em breve",
            NotificationTypes.WaitlistInvited => $"Abriu vaga em {match}: você foi convidado",
            NotificationTypes.BadgeUnlocked => item.BadgeCount > 1
                ? $"Você conquistou {item.BadgeCount} emblemas"
                : item.BadgeName is null ? "Você conquistou um novo emblema" : $"Você conquistou o emblema {item.BadgeName}",
            NotificationTypes.MatchGroupInvited => item.PendingApproval
                ? $"{actor} convidou você para {match}: pedido enviado, aguardando aprovação"
                : $"{actor} convidou você para {match}: sua vaga está confirmada",
            NotificationTypes.DirectMessage => $"Nova mensagem de {actor}",
            NotificationTypes.SubscriptionPaymentFailed => "Sua assinatura de organizador foi encerrada por falha no pagamento",
            NotificationTypes.MatchChatMessages => $"Novas mensagens em {match}",
            NotificationTypes.GroupInvited => $"{actor} convidou você para o grupo {item.GroupName ?? GroupFallback}",
            NotificationTypes.GroupInviteAccepted => $"{actor} entrou no grupo {item.GroupName ?? GroupFallback}",
            _ => GenericText,
        };
    }

    private static string BuildCancelledText(ResolvedNotification item)
    {
        if (!item.IsSeries)
        {
            return item.MatchName is null
                ? "Uma partida em que você está foi cancelada"
                : $"A partida {item.MatchName} foi cancelada";
        }

        var count = item.SeriesDateCount;
        var dates = count > 0 ? $" ({count} {(count == 1 ? "data" : "datas")})" : string.Empty;

        return item.MatchName is null
            ? $"Uma série de partidas foi cancelada{dates}"
            : $"A série de {item.MatchName} foi cancelada{dates}";
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.GetCultureInfo("pt-BR")) + text[1..];
}
