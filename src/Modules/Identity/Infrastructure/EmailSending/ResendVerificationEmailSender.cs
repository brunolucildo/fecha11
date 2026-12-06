using System.Net.Http.Json;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Envio real via API do Resend (<c>POST https://api.resend.com/emails</c>),
/// com <see cref="HttpClient"/> puro — a API do Resend é um único POST com
/// JSON, não justifica um SDK de terceiro (plano da spec 0002,
/// "Integrações"). O <see cref="HttpClient"/> é injetado via
/// <c>IHttpClientFactory</c> (tipado), já configurado em <c>Program.cs</c>
/// com <c>BaseAddress</c> e o header <c>Authorization: Bearer</c> lido de
/// <c>RESEND_API_KEY</c>.
/// </summary>
public sealed class ResendVerificationEmailSender(HttpClient httpClient) : IVerificationEmailSender
{
    // Remetente do e-mail transacional — domínio do produto (`.docs/BRAND.md`).
    // Ajustável sem quebrar contrato quando o domínio for verificado no Resend.
    private const string FromAddress = "Fecha11 <verificacao@fecha11.app>";

    public async Task SendAsync(string toEmail, string confirmationLink, CancellationToken cancellationToken)
    {
        var payload = new
        {
            from = FromAddress,
            to = new[] { toEmail },
            subject = "Confirme seu e-mail no Fecha11",
            html = BuildHtml(confirmationLink),
        };

        using var response = await httpClient.PostAsJsonAsync("emails", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static string BuildHtml(string confirmationLink) =>
        $"""
         <p>Falta pouco! Clique no link abaixo para confirmar seu e-mail e ativar sua conta no Fecha11:</p>
         <p><a href="{confirmationLink}">Confirmar e-mail</a></p>
         <p>Se você não pediu este cadastro, ignore esta mensagem.</p>
         """;
}
