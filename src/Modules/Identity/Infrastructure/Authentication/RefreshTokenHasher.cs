using System.Security.Cryptography;
using System.Text;

namespace Fecha11.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// Hash SHA-256 do refresh token opaco (ADR 0009) — o banco nunca guarda o
/// valor em texto puro, só o hash (mesmo princípio já usado para senha). Sem
/// salt de propósito: o token já nasce com 256 bits de entropia aleatória
/// (<c>RandomNumberGenerator.GetBytes(32)</c>, gerado por quem cria o token),
/// salt não agrega proteção contra força bruta aqui e impediria localizar o
/// token pelo índice único de <c>TokenHash</c>. Reaproveitado pela Fatia 2
/// (rotação/detecção de reuso).
/// </summary>
public static class RefreshTokenHasher
{
    public static string Hash(string refreshTokenPlainText)
    {
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(refreshTokenPlainText));
        return Convert.ToHexStringLower(hashBytes);
    }
}
