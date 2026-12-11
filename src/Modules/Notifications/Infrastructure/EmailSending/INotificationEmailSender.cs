namespace Fecha11.Modules.Notifications.Infrastructure.EmailSending;

/// <summary>
/// Envio do e-mail de uma notificação (spec 0019). Implementações lançam
/// <see cref="NotificationEmailSendException"/> quando o provedor recusa ou
/// falha; o job decide entre nova tentativa e falha definitiva.
/// </summary>
public interface INotificationEmailSender
{
    Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken cancellationToken);
}

/// <summary>
/// Falha de envio. <see cref="IsPermanent"/> é verdadeiro para recusas que não
/// mudam ao repetir (HTTP 4xx exceto 429); falso para 429, 5xx e timeout.
/// A mensagem nunca carrega e-mail, assunto, corpo nem a resposta do provedor.
/// </summary>
public sealed class NotificationEmailSendException(string message, bool isPermanent, Exception? innerException = null)
    : Exception(message, innerException)
{
    public bool IsPermanent { get; } = isPermanent;
}
