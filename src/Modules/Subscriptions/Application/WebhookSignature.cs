using System.Security.Cryptography;
using System.Text;

namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>
/// Assinatura HMAC-SHA256 de webhook no formato <c>t=&lt;unix&gt;,v1=&lt;hex&gt;[,v1=&lt;hex&gt;]</c> (vários <c>v1</c> aceitos; <c>v0</c> ignorado) sobre <c>"&lt;t&gt;.&lt;corpo&gt;"</c>
/// (spec 0029, A2): comparação em tempo constante e janela de tolerância contra replay.
/// </summary>
public static class WebhookSignature
{
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    private const long MinUnixSeconds = -62135596800;
    private const long MaxUnixSeconds = 253402300799;

    public static string Sign(string secret, DateTimeOffset timestamp, string rawBody)
    {
        var unix = timestamp.ToUnixTimeSeconds();
        return $"t={unix},v1={Compute(secret, unix, rawBody)}";
    }

    public static bool Verify(string secret, string? header, string rawBody, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(header) || string.IsNullOrEmpty(secret))
        {
            return false;
        }

        long? unix = null;
        var signatures = new List<string>();
        foreach (var part in header.Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2)
            {
                continue;
            }

            if (kv[0].Trim() == "t" && long.TryParse(kv[1], out var parsed))
            {
                unix = parsed;
            }
            else if (kv[0].Trim() == "v1")
            {
                signatures.Add(kv[1].Trim());
            }
        }

        if (unix is null || signatures.Count == 0)
        {
            return false;
        }

        // Fora da faixa de DateTimeOffset, FromUnixTimeSeconds lançaria (e o webhook anônimo viraria 500).
        if (unix.Value is < MinUnixSeconds or > MaxUnixSeconds)
        {
            return false;
        }

        var age = now - DateTimeOffset.FromUnixTimeSeconds(unix.Value);
        if (age.Duration() > Tolerance)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Compute(secret, unix.Value, rawBody));
        var matched = false;
        foreach (var signature in signatures)
        {
            var provided = Encoding.ASCII.GetBytes(signature.ToLowerInvariant());
            // Acumula sem retornar cedo: aceita rotação de segredo (vários v1) sem vazar tempo.
            matched |= CryptographicOperations.FixedTimeEquals(expected, provided);
        }

        return matched;
    }

    private static string Compute(string secret, long unix, string rawBody)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var payload = Encoding.UTF8.GetBytes($"{unix}.{rawBody}");
        return Convert.ToHexString(HMACSHA256.HashData(key, payload)).ToLowerInvariant();
    }
}
