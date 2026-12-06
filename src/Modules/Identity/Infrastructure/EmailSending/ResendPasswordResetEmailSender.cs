using System.Net.Http.Json;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Envio real via API do Resend (<c>POST https://api.resend.com/emails</c>),
/// mesmo padrão exato de <see cref="ResendVerificationEmailSender"/> — classe
/// própria do e-mail de redefinição de senha (plano, "Decisões"), não uma
/// generalização. <see cref="HttpClient"/> injetado via
/// <c>IHttpClientFactory</c> (tipado), já configurado em <c>Program.cs</c>
/// com <c>BaseAddress</c> e o header <c>Authorization: Bearer</c> lido de
/// <c>RESEND_API_KEY</c> (mesma chave do sender de verificação — mesma
/// conta/API do Resend).
/// </summary>
public sealed class ResendPasswordResetEmailSender(HttpClient httpClient) : IPasswordResetEmailSender
{
    // Remetente do e-mail transacional — domínio do produto (`.docs/BRAND.md`).
    // Ajustável sem quebrar contrato quando o domínio for verificado no Resend.
    private const string FromAddress = "Fecha11 <redefinicao@fecha11.app>";

    public async Task SendAsync(string toEmail, string resetLink, CancellationToken cancellationToken)
    {
        var payload = new
        {
            from = FromAddress,
            to = new[] { toEmail },
            subject = "Redefinir sua senha no Fecha11",
            html = BuildHtml(resetLink),
        };

        using var response = await httpClient.PostAsJsonAsync("emails", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static string BuildHtml(string resetLink) =>
        $"""
         <p>Recebemos um pedido para redefinir sua senha no Fecha11. Clique no link abaixo para escolher uma nova senha:</p>
         <p><a href="{resetLink}">Redefinir senha</a></p>
         <p>Se você não pediu essa redefinição, ignore esta mensagem — sua senha atual continua válida.</p>
         """;
}
