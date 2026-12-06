namespace Fecha11.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// Opções de emissão/validação do access token JWT (ADR 0009). <c>Issuer</c>/
/// <c>Audience</c> não aparecem aqui de propósito — são constantes no código
/// (<see cref="JwtTokenGenerator.Issuer"/>/<see cref="JwtTokenGenerator.Audience"/>),
/// não configuração: não há ganho real em torná-las configuráveis, só risco
/// de erro de configuração.
/// </summary>
public sealed class JwtOptions
{
    /// <summary>
    /// Chave de assinatura simétrica (HS256), lida de <c>JWT_SIGNING_KEY</c>
    /// em <c>Program.cs</c> (fail-closed fora de Development) — nunca
    /// hard-coded aqui.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>
    /// Vida do access token. Configurável (não uma constante) para que um
    /// teste de integração (Fatia 2) possa sobrescrever com um valor curto e
    /// provar expiração real sem esperar 15 minutos de verdade.
    /// </summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
}
