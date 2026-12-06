using System.Collections.Concurrent;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Fake de desenvolvimento (R4) — registrado só quando
/// <c>IHostEnvironment.IsDevelopment()</c> é verdadeiro (ver
/// <c>Program.cs</c>). Guarda em memória o último link de confirmação
/// "enviado" por e-mail normalizado, consumido pelo endpoint de dev
/// <c>GET /api/v1/dev/last-email</c> (mapeado condicionalmente, só em
/// Development).
/// </summary>
public sealed class FakeVerificationEmailSender : IVerificationEmailSender
{
    private readonly ConcurrentDictionary<string, string> _lastLinkByEmail = new();

    public Task SendAsync(string toEmail, string confirmationLink, CancellationToken cancellationToken)
    {
        _lastLinkByEmail[Normalize(toEmail)] = confirmationLink;
        return Task.CompletedTask;
    }

    /// <summary>Último link de confirmação capturado para o e-mail informado, se houver.</summary>
    public bool TryGetLastLink(string email, out string confirmationLink)
    {
        if (_lastLinkByEmail.TryGetValue(Normalize(email), out var link))
        {
            confirmationLink = link;
            return true;
        }

        confirmationLink = string.Empty;
        return false;
    }

    private static string Normalize(string email) => email.Trim().ToUpperInvariant();
}
