using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Fecha11.Modules.Identity.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Fecha11.Modules.Identity.Infrastructure.Authentication;

/// <summary>Access token emitido + quando expira — o controller precisa dos dois para o corpo da resposta.</summary>
public sealed record GeneratedAccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Gera o access token JWT (HS256, ADR 0009). Claims: <c>sub</c> +
/// <see cref="ClaimTypes.NameIdentifier"/> (ambos com o Guid do usuário como
/// string — <c>EmailVerifiedHandler</c>/<c>UserManager.GetUserAsync(ClaimsPrincipal)</c>
/// leem <see cref="ClaimTypes.NameIdentifier"/> por padrão; incluído
/// explicitamente, não depende só do mapeamento automático do <c>sub</c>),
/// <c>jti</c> (novo a cada emissão), <c>iat</c>, <c>exp</c>. Nunca inclui
/// e-mail ou qualquer outro dado pessoal: o payload é só assinado, não
/// criptografado — legível por quem capturar o token.
/// </summary>
public sealed class JwtTokenGenerator(IOptions<JwtOptions> options)
{
    /// <summary>Constantes de código (ADR 0009) — nunca configuração/variável de ambiente.</summary>
    public const string Issuer = "fecha11-api";

    public const string Audience = "fecha11-web";

    public GeneratedAccessToken Generate(ApplicationUser user)
    {
        var jwtOptions = options.Value;
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(jwtOptions.AccessTokenLifetime);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };

        var signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: signingCredentials);

        var tokenText = new JwtSecurityTokenHandler().WriteToken(token);

        return new GeneratedAccessToken(tokenText, expiresAt);
    }
}
