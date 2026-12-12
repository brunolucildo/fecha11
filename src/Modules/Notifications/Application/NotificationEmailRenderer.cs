using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.EmailSending;
using Fecha11.Shared.Contracts.Notifications;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Assunto, HTML e texto puro de um e-mail de notificação, prontos para o envio.</summary>
public sealed record RenderedNotificationEmail(string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Renderiza o e-mail de uma notificação (spec 0019), em pt-BR e no tom de
/// <c>BRAND.md</c>. Os dados vêm do <see cref="NotificationContentResolver"/>
/// (o mesmo do feed in-app); o link é o relativo do feed prefixado por
/// <see cref="NotificationEmailOptions.FrontendBaseUrl"/>, sem
/// <c>?redirect=</c>. Todo dado dinâmico passa por <see cref="HtmlEncoder"/> no
/// HTML (inclusive o <c>href</c>) e o assunto nunca carrega caractere de
/// controle. Tipo desconhecido não tem template: devolve <c>null</c>, sem texto
/// genérico.
/// </summary>
public sealed class NotificationEmailRenderer(NotificationContentResolver resolver, NotificationEmailOptions options)
{
    private const int MaxSubjectLength = 150;
    private const string MatchFallback = "uma partida";
    private const string FooterText =
        "Este é um aviso automático do Fecha11 sobre uma partida em que você está envolvido. Não precisa responder este e-mail.";

    private const string BadgeFooterText =
        "Este é um aviso automático do Fecha11 sobre o seu perfil. Não precisa responder este e-mail.";

    private const string GroupFooterText =
        "Este é um aviso automático do Fecha11 sobre um grupo de amigos. Não precisa responder este e-mail.";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Um item por notificação, na mesma ordem; <c>null</c> quando o tipo não tem template.</summary>
    public async Task<IReadOnlyList<RenderedNotificationEmail?>> RenderAsync(
        IReadOnlyList<Notification> notifications,
        CancellationToken cancellationToken)
    {
        var resolved = await resolver.ResolveAsync(notifications, cancellationToken);

        return resolved.Select(Render).ToList();
    }

    private RenderedNotificationEmail? Render(ResolvedNotification item)
    {
        var actor = Clean(item.Actor);
        var cleanMatchName = item.MatchName is null ? null : Clean(item.MatchName);
        var matchName = cleanMatchName is { Length: > 0 } ? cleanMatchName : null;
        var match = matchName ?? MatchFallback;

        var content = BuildContent(item, actor, matchName, match);
        if (content is null)
        {
            return null;
        }

        var absoluteLink = item.Link is null ? null : options.FrontendBaseUrl + item.Link;

        return new RenderedNotificationEmail(
            BuildSubject(content.Subject),
            BuildHtml(content, absoluteLink),
            BuildText(content, absoluteLink));
    }

    private static EmailContent? BuildContent(ResolvedNotification item, string actor, string? matchName, string match) =>
        item.Notification.Type switch
        {
            NotificationTypes.ReservationRequested => new EmailContent(
                $"{actor} pediu vaga em {match}",
                $"{actor} pediu vaga em {match}.",
                "Dá uma olhada no pedido e decide se fecha o time com essa pessoa.",
                "Ver pedidos"),
            NotificationTypes.ReservationApproved => new EmailContent(
                $"Você tá dentro! Vaga confirmada em {match}",
                $"Você tá dentro! Sua vaga em {match} foi confirmada.",
                "Te vemos na quadra.",
                "Ver a partida"),
            NotificationTypes.ReservationRejected => new EmailContent(
                $"Seu pedido de vaga em {match} não foi aceito",
                $"Dessa vez o organizador não aceitou seu pedido de vaga em {match}.",
                "Tem muita partida por aí precisando de gente. Vale procurar outra.",
                "Ver a partida"),
            NotificationTypes.ReservationCancelledByParticipant => new EmailContent(
                $"{actor} cancelou a vaga em {match}",
                $"{actor} cancelou a vaga em {match}.",
                "Abriu uma vaga na sua partida.",
                "Ver a partida"),
            NotificationTypes.ReservationRemoved => new EmailContent(
                $"Você foi removido de {match}",
                $"O organizador tirou você da lista de {match}.",
                null,
                "Ver a partida"),
            NotificationTypes.MatchUpdated => new EmailContent(
                matchName is null ? "Uma partida em que você está foi atualizada" : $"A partida {matchName} foi atualizada",
                matchName is null
                    ? "Uma partida em que você está foi atualizada."
                    : $"O organizador mudou informações de {matchName}.",
                "Confere os detalhes para não ser pego de surpresa.",
                "Ver a partida"),
            NotificationTypes.MatchCancelled => BuildCancelledContent(item, matchName),
            NotificationTypes.MatchReminder => new EmailContent(
                $"{Capitalize(match)} começa em breve",
                $"{Capitalize(match)} começa em breve.",
                "Separa a chuteira e confere o horário e o local.",
                "Ver a partida"),
            NotificationTypes.WaitlistInvited => new EmailContent(
                $"Abriu vaga em {match}: você foi convidado",
                $"Abriu uma vaga em {match} e você foi convidado, por estar na lista de espera.",
                "Entra na partida para garantir seu lugar.",
                "Ver a partida"),
            NotificationTypes.MatchGroupInvited => new EmailContent(
                $"{actor} convidou você para {match}",
                item.PendingApproval
                    ? $"{actor} convidou seu grupo para {match}. Seu pedido foi enviado e aguarda a aprovação do organizador."
                    : $"{actor} convidou seu grupo para {match}. Sua vaga está confirmada.",
                "Se não puder ir, cancele a vaga para liberar o lugar.",
                "Ver a partida"),
            NotificationTypes.BadgeUnlocked => BuildBadgeContent(item),
            NotificationTypes.GroupInvited => BuildGroupContent(item, actor, invited: true),
            NotificationTypes.GroupInviteAccepted => BuildGroupContent(item, actor, invited: false),
            _ => null,
        };

    private static EmailContent BuildGroupContent(ResolvedNotification item, string actor, bool invited)
    {
        var group = item.GroupName is null ? "um grupo" : Clean(item.GroupName);
        var headline = invited ? $"{actor} convidou você para o grupo {group}" : $"{actor} entrou no grupo {group}";

        return new EmailContent(
            invited ? $"Convite para o grupo {group}" : $"{actor} entrou no grupo {group}",
            $"{headline}.",
            invited ? "Aceite ou recuse o convite no Fecha11." : "Sua turma está crescendo.",
            invited ? "Ver convite" : "Ver o grupo",
            GroupFooterText);
    }

    private static EmailContent BuildBadgeContent(ResolvedNotification item)
    {
        var headline = item.BadgeCount > 1
            ? $"Você conquistou {item.BadgeCount} emblemas"
            : item.BadgeName is null ? "Você conquistou um novo emblema" : $"Você conquistou o emblema {Clean(item.BadgeName)}";

        return new EmailContent(
            headline,
            $"{headline}.",
            "Abre o seu perfil para ver todos os emblemas.",
            "Ver meus emblemas",
            BadgeFooterText);
    }

    private static EmailContent BuildCancelledContent(ResolvedNotification item, string? matchName)
    {
        if (!item.IsSeries)
        {
            var subject = matchName is null ? "Uma partida em que você está foi cancelada" : $"A partida {matchName} foi cancelada";
            return new EmailContent(subject, $"{subject}.", "O organizador cancelou essa partida.", "Ver a partida");
        }

        var count = item.SeriesDateCount;
        var dates = count > 0 ? $" ({count} {(count == 1 ? "data" : "datas")})" : string.Empty;
        var seriesSubject = matchName is null
            ? $"Uma série de partidas foi cancelada{dates}"
            : $"A série de {matchName} foi cancelada{dates}";

        return new EmailContent(seriesSubject, $"{seriesSubject}.", "O organizador cancelou todas essas datas.", "Ver a partida");
    }

    private static string BuildSubject(string subject)
    {
        var clean = Clean(subject);

        return clean.Length <= MaxSubjectLength ? clean : clean[..MaxSubjectLength].TrimEnd();
    }

    private static string BuildHtml(EmailContent content, string? absoluteLink)
    {
        var encoder = HtmlEncoder.Default;
        var html = new StringBuilder();

        html.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>")
            .Append(encoder.Encode(content.Subject))
            .Append("</title></head><body style=\"margin:0;padding:0;background:#F3F6F2;\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#F3F6F2;padding:24px 0;\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"560\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;width:100%;background:#FFFFFF;border:1px solid #D7E2DA;border-radius:8px;font-family:Arial,Helvetica,sans-serif;color:#15241C;\">")
            .Append("<tr><td style=\"background:#15241C;color:#8EE04E;padding:16px 24px;font-size:20px;font-weight:bold;border-radius:8px 8px 0 0;\">Fecha11</td></tr>")
            .Append("<tr><td style=\"padding:24px;\">")
            .Append("<p style=\"margin:0 0 12px 0;font-size:18px;font-weight:bold;line-height:1.4;\">")
            .Append(encoder.Encode(content.Headline))
            .Append("</p>");

        if (content.Detail is not null)
        {
            html.Append("<p style=\"margin:0 0 20px 0;font-size:15px;line-height:1.5;color:#51665A;\">")
                .Append(encoder.Encode(content.Detail))
                .Append("</p>");
        }

        if (absoluteLink is not null)
        {
            html.Append("<p style=\"margin:0 0 8px 0;\"><a href=\"")
                .Append(encoder.Encode(absoluteLink))
                .Append("\" style=\"display:inline-block;background:#3F7A14;color:#FFFFFF;text-decoration:none;font-weight:bold;font-size:15px;padding:12px 20px;border-radius:6px;\">")
                .Append(encoder.Encode(content.CtaLabel))
                .Append("</a></p>");
        }

        html.Append("</td></tr><tr><td style=\"padding:16px 24px;border-top:1px solid #D7E2DA;font-size:12px;line-height:1.5;color:#51665A;\">")
            .Append(encoder.Encode(content.Footer ?? FooterText))
            .Append("</td></tr></table></td></tr></table></body></html>");

        return html.ToString();
    }

    private static string BuildText(EmailContent content, string? absoluteLink)
    {
        var text = new StringBuilder();
        text.AppendLine(content.Headline);

        if (content.Detail is not null)
        {
            text.AppendLine().AppendLine(content.Detail);
        }

        if (absoluteLink is not null)
        {
            text.AppendLine().Append(content.CtaLabel).Append(": ").AppendLine(absoluteLink);
        }

        text.AppendLine().AppendLine("--").AppendLine(content.Footer ?? FooterText);

        return text.ToString();
    }

    /// <summary>Troca caracteres de controle (CR, LF, tab etc.) por espaço e normaliza espaços repetidos.</summary>
    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], PtBr) + text[1..];

    private sealed record EmailContent(string Subject, string Headline, string? Detail, string CtaLabel, string? Footer = null);
}
