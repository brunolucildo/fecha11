using System.Text;
using System.Text.Json;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Notifications;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Conteúdo de um push: título, corpo, URL relativa a abrir e tag.</summary>
public sealed record RenderedNotificationPush(string Title, string Body, string Url, string Tag)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Acentos legíveis (payload menor); o texto é exibido como texto puro, nunca como HTML.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => JsonSerializer.Serialize(new { title = Title, body = Body, url = Url, tag = Tag }, JsonOptions);
}

/// <summary>
/// Texto do push por tipo (spec 0020, plano A13): só o nome da partida e
/// data/hora (America/Sao_Paulo); nunca endereço nem nome de outras pessoas, já
/// que a tela de bloqueio é pública. O nome da partida é texto livre: perde
/// caracteres de controle e é truncado em 60. Tipo desconhecido não tem texto.
/// </summary>
public sealed class NotificationPushRenderer(NotificationContentResolver resolver)
{
    private const int MaxMatchNameLength = 60;
    private const string FallbackUrl = "/notificacoes";
    private const string MatchFallback = "uma partida";
    private const string GroupFallback = "um grupo";

    private static readonly TimeZoneInfo SaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<IReadOnlyList<RenderedNotificationPush?>> RenderAsync(
        IReadOnlyList<Notification> notifications,
        CancellationToken cancellationToken)
    {
        var resolved = await resolver.ResolveAsync(notifications, cancellationToken);

        return resolved.Select(Render).ToList();
    }

    private static RenderedNotificationPush? Render(ResolvedNotification item)
    {
        var name = CleanName(item.MatchName);
        var match = name ?? MatchFallback;
        var when = item.StartsAt is { } startsAt ? FormatWhen(startsAt) : null;
        var onWhen = when is null ? string.Empty : $" ({when})";

        var text = item.Notification.Type switch
        {
            NotificationTypes.ReservationRequested => ("Novo pedido de vaga", $"Alguém pediu vaga em {match}{onWhen}."),
            NotificationTypes.ReservationApproved => ("Vaga confirmada", $"Você tá dentro de {match}{onWhen}."),
            NotificationTypes.ReservationRejected => ("Pedido de vaga não aceito", $"Dessa vez não deu em {match}."),
            NotificationTypes.ReservationCancelledByParticipant => ("Abriu uma vaga", $"Alguém cancelou a vaga em {match}{onWhen}."),
            NotificationTypes.ReservationRemoved => ("Você saiu da lista", $"O organizador tirou você de {match}."),
            NotificationTypes.MatchUpdated => ("Partida atualizada", $"{Capitalize(match)} teve informações alteradas{onWhen}."),
            NotificationTypes.MatchCancelled => item.IsSeries
                ? ("Série cancelada", $"A série de {match} foi cancelada.")
                : ("Partida cancelada", $"{Capitalize(match)} foi cancelada{onWhen}."),
            NotificationTypes.MatchReminder => ("Partida em breve", $"{Capitalize(match)} começa em breve{onWhen}."),
            NotificationTypes.WaitlistInvited => ("Abriu vaga para você", $"Você foi convidado para {match}{onWhen}."),
            NotificationTypes.BadgeUnlocked => item.BadgeCount > 1
                ? ("Novos emblemas", $"Você conquistou {item.BadgeCount} emblemas.")
                : ("Novo emblema", item.BadgeName is null ? "Você conquistou um novo emblema." : $"Você conquistou: {item.BadgeName}."),
            NotificationTypes.MatchGroupInvited => item.PendingApproval
                ? ("Convite para a partida", $"Você foi convidado para {match}{onWhen}: aguardando aprovação.")
                : ("Convite para a partida", $"Você foi convidado para {match}{onWhen}: vaga confirmada."),
            NotificationTypes.DirectMessage => ("Nova mensagem", "Você tem uma nova mensagem."),
            NotificationTypes.SubscriptionPaymentFailed => ("Assinatura encerrada", "O pagamento da sua assinatura de organizador falhou e ela foi encerrada."),
            NotificationTypes.MatchChatMessages => ("Novas mensagens", $"Tem conversa nova em {match}{onWhen}."),
            NotificationTypes.GroupInvited => ("Convite de grupo", $"Você foi convidado para o grupo {CleanName(item.GroupName) ?? GroupFallback}."),
            NotificationTypes.GroupInviteAccepted => ("Novo no grupo", $"Alguém aceitou seu convite para o grupo {CleanName(item.GroupName) ?? GroupFallback}."),
            _ => default((string, string)?),
        };

        if (text is not { } content)
        {
            return null;
        }

        return new RenderedNotificationPush(
            content.Item1,
            content.Item2,
            item.Link is { } link && link.StartsWith('/') && !link.StartsWith("//", StringComparison.Ordinal) ? link : FallbackUrl,
            item.Notification.Id.ToString());
    }

    private static string FormatWhen(DateTimeOffset startsAt)
    {
        var local = TimeZoneInfo.ConvertTime(startsAt, SaoPaulo);

        return $"{local:dd/MM} às {local:HH:mm}";
    }

    private static string? CleanName(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var clean = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0)
        {
            return null;
        }

        return clean.Length <= MaxMatchNameLength ? clean : clean[..(MaxMatchNameLength - 1)].TrimEnd() + "…";
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
