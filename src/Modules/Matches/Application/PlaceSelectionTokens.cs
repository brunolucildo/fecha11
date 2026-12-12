using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Validade do <c>selectionToken</c> (padrão 10 minutos; os testes usam valores curtos/negativos).</summary>
public sealed record PlaceSelectionTokenOptions(TimeSpan Lifetime);

/// <summary>
/// <c>selectionToken</c> do fluxo "usar imagem do local" (spec 0015, D3/IDOR): selado com
/// Data Protection (chaves já ficam no banco) e com validade, amarrado a
/// <c>{matchId, userId, placeId}</c>. O <c>PUT .../image/place</c> aceita <b>só</b> o token — o
/// <c>placeId</c> nunca vem do cliente, então ninguém grava um local escolhido por outra pessoa
/// ou para outra partida.
/// </summary>
public sealed class PlaceSelectionTokens(IDataProtectionProvider provider, PlaceSelectionTokenOptions options)
{
    private readonly ITimeLimitedDataProtector protector =
        provider.CreateProtector("Fecha11.Matches.PlaceSelection.v1").ToTimeLimitedDataProtector();

    public string Create(Guid matchId, Guid userId, string placeId) =>
        protector.Protect(string.Create(CultureInfo.InvariantCulture, $"{matchId:N}|{userId:N}|{placeId}"), options.Lifetime);

    /// <summary><c>null</c> se o token é inválido, expirado ou de outra partida/outro usuário.</summary>
    public string? ReadPlaceId(string? token, Guid matchId, Guid userId)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2000)
        {
            return null;
        }

        string payload;
        try
        {
            payload = protector.Unprotect(token);
        }
        catch (CryptographicException)
        {
            return null;
        }

        var parts = payload.Split('|', 3);
        if (parts.Length != 3
            || !Guid.TryParseExact(parts[0], "N", out var tokenMatch) || tokenMatch != matchId
            || !Guid.TryParseExact(parts[1], "N", out var tokenUser) || tokenUser != userId
            || parts[2].Length == 0)
        {
            return null;
        }

        return parts[2];
    }
}
