namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Envio do e-mail de redefinição de senha (R1 —
/// `.specs/0004-password-recovery-change.md`). Classe própria, não uma
/// generalização de <see cref="IVerificationEmailSender"/> (plano, "Decisões"
/// — "classes próprias, por simetria com a spec 0002": abstração
/// especulativa evitada, `.docs/DEVELOPMENT.md`). Duas implementações:
/// <see cref="ResendPasswordResetEmailSender"/> (produção/qualquer ambiente
/// fora de Development) e <see cref="FakePasswordResetEmailSender"/> (só
/// Development) — a escolha de qual registrar é feita em <c>Program.cs</c>,
/// mesmo padrão exato de <see cref="IVerificationEmailSender"/>.
/// </summary>
public interface IPasswordResetEmailSender
{
    Task SendAsync(string toEmail, string resetLink, CancellationToken cancellationToken);
}
