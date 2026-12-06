using System.Collections.Concurrent;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Fake de desenvolvimento (R1 — spec 0004), mesmo padrão exato de
/// <see cref="FakeVerificationEmailSender"/> — registrado só quando
/// <c>IHostEnvironment.IsDevelopment()</c> é verdadeiro (ver
/// <c>Program.cs</c>). Guarda em memória o último link de redefinição
/// "enviado" por e-mail normalizado, consumido pelo endpoint de dev
/// <c>GET /api/v1/dev/last-password-reset-email</c> (mapeado
/// condicionalmente, só em Development).
/// </summary>
public sealed class FakePasswordResetEmailSender : IPasswordResetEmailSender
{
    private readonly ConcurrentDictionary<string, string> _lastLinkByEmail = new();

    public Task SendAsync(string toEmail, string resetLink, CancellationToken cancellationToken)
    {
        _lastLinkByEmail[Normalize(toEmail)] = resetLink;
        return Task.CompletedTask;
    }

    /// <summary>Último link de redefinição capturado para o e-mail informado, se houver.</summary>
    public bool TryGetLastLink(string email, out string resetLink)
    {
        if (_lastLinkByEmail.TryGetValue(Normalize(email), out var link))
        {
            resetLink = link;
            return true;
        }

        resetLink = string.Empty;
        return false;
    }

    private static string Normalize(string email) => email.Trim().ToUpperInvariant();
}
