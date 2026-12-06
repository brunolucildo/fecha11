namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Envio do e-mail de verificação (R4). Duas implementações:
/// <see cref="ResendVerificationEmailSender"/> (produção/qualquer ambiente
/// fora de Development) e <see cref="FakeVerificationEmailSender"/> (só
/// Development) — a escolha de qual registrar é feita em <c>Program.cs</c>,
/// onde a ausência de <c>RESEND_API_KEY</c> fora de Development falha o host
/// (fail-closed, nunca um sender silenciosamente quebrado).
/// </summary>
public interface IVerificationEmailSender
{
    Task SendAsync(string toEmail, string confirmationLink, CancellationToken cancellationToken);
}
