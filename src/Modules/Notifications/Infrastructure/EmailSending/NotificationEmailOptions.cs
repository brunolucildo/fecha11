namespace Fecha11.Modules.Notifications.Infrastructure.EmailSending;

/// <summary>
/// Configuração dos links dos e-mails (spec 0019). <see cref="FrontendBaseUrl"/>
/// vem de <c>FRONTEND_URL</c>, já normalizada (absoluta, sem barra final).
/// </summary>
public sealed record NotificationEmailOptions(string FrontendBaseUrl);
