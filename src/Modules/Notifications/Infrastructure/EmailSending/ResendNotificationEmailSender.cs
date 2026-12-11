using System.Net.Http.Json;

namespace Fecha11.Modules.Notifications.Infrastructure.EmailSending;

/// <summary>
/// Envio real via API do Resend (<c>POST /emails</c>) com <see cref="HttpClient"/>
/// tipado, configurado em <c>Program.cs</c> (<c>BaseAddress</c>, Bearer e timeout
/// de 10 s). Não registra e-mail, assunto, corpo nem o corpo da resposta.
/// </summary>
public sealed class ResendNotificationEmailSender(HttpClient httpClient) : INotificationEmailSender
{
    private const string FromAddress = "Fecha11 <notificacoes@fecha11.app>";

    public async Task SendAsync(
        string toEmail,
        string subject,
        string htmlBody,
        string textBody,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            from = FromAddress,
            to = new[] { toEmail },
            subject,
            html = htmlBody,
            text = textBody,
        };

        HttpResponseMessage response;
        try
        {
            response = await httpClient.PostAsJsonAsync("emails", payload, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new NotificationEmailSendException("Falha de rede ao enviar o e-mail.", isPermanent: false, exception);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new NotificationEmailSendException("Tempo esgotado ao enviar o e-mail.", isPermanent: false, exception);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var statusCode = (int)response.StatusCode;
            var isPermanent = statusCode is >= 400 and < 500 && statusCode != 429;
            throw new NotificationEmailSendException($"O provedor de e-mail respondeu HTTP {statusCode}.", isPermanent);
        }
    }
}
