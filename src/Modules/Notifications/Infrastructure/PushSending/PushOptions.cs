using System.Net;
using Microsoft.Extensions.Configuration;

namespace Fecha11.Modules.Notifications.Infrastructure.PushSending;

/// <summary>
/// Configuração do Web Push (spec 0020): par de chaves VAPID, assunto (<c>mailto:</c> ou
/// <c>https:</c>) e a allowlist de hosts de serviços de push aceitos como endpoint de
/// assinatura (anti-SSRF: o servidor faz <c>POST</c> nesses endpoints). Cada entrada da
/// allowlist casa o host exato ou qualquer subdomínio dele (fronteira de ponto).
/// </summary>
public sealed record PushOptions(
    string PublicKey,
    string PrivateKey,
    string Subject,
    IReadOnlyList<string> AllowedEndpointHosts)
{
    public static readonly IReadOnlyList<string> DefaultAllowedEndpointHosts =
    [
        "fcm.googleapis.com",
        "push.services.mozilla.com",
        "notify.windows.com",
        "web.push.apple.com",
    ];

    /// <summary>
    /// Lê <c>VAPID_PUBLIC_KEY</c>, <c>VAPID_PRIVATE_KEY</c>, <c>VAPID_SUBJECT</c> e
    /// <c>Push:AllowedEndpointHosts</c>. Lança <see cref="InvalidOperationException"/> se algo
    /// estiver ausente ou malformado (fail-closed fora de <c>Development</c>, ver
    /// <c>.docs/INFRASTRUCTURE.md</c>).
    /// </summary>
    public static PushOptions FromConfiguration(IConfiguration configuration)
    {
        var publicKey = configuration["VAPID_PUBLIC_KEY"]?.Trim();
        var privateKey = configuration["VAPID_PRIVATE_KEY"]?.Trim();
        var subject = configuration["VAPID_SUBJECT"]?.Trim();

        if (!IsKey(publicKey, 65, 0x04)
            || !IsKey(privateKey, 32, null)
            || string.IsNullOrWhiteSpace(subject)
            || !(subject.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || (Uri.TryCreate(subject, UriKind.Absolute, out var subjectUri) && subjectUri.Scheme == Uri.UriSchemeHttps)))
        {
            throw new InvalidOperationException(
                "VAPID_PUBLIC_KEY (base64url, 65 bytes), VAPID_PRIVATE_KEY (base64url, 32 bytes) e VAPID_SUBJECT " +
                "(mailto: ou https:) ausentes ou inválidas. Fora de Development, o host não pode subir sem o Web Push " +
                "configurado (fail-closed, ver .docs/INFRASTRUCTURE.md).");
        }

        var configuredHosts = configuration.GetSection("Push:AllowedEndpointHosts").Get<string[]>();
        var hosts = configuredHosts is { Length: > 0 }
            ? configuredHosts.Select(host => host.Trim().ToLowerInvariant()).ToList()
            : DefaultAllowedEndpointHosts.ToList();

        if (hosts.Any(host => !IsDnsName(host)))
        {
            throw new InvalidOperationException(
                "Push:AllowedEndpointHosts só aceita nomes DNS (sem esquema, porta, IP nem localhost).");
        }

        return new PushOptions(publicKey!, privateKey!, subject, hosts);
    }

    private static bool IsKey(string? value, int expectedBytes, byte? firstByte)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var bytes = TryDecodeBase64Url(value);
        return bytes is not null && bytes.Length == expectedBytes && (firstByte is null || bytes[0] == firstByte);
    }

    /// <summary>Decodifica base64url sem padding; <c>null</c> se inválido.</summary>
    public static byte[]? TryDecodeBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool IsDnsName(string host) =>
        host.Length is > 0 and <= 253
        && host.Contains('.')
        && !host.Contains('/') && !host.Contains(':') && !host.Contains('@')
        && !IPAddress.TryParse(host, out _)
        && host.Split('.').All(label => label.Length is > 0 and <= 63
            && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            && !label.StartsWith('-') && !label.EndsWith('-'));
}
