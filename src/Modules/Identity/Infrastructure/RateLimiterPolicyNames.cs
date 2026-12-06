namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Nomes das policies de rate limiting (<c>Microsoft.AspNetCore.RateLimiting</c>,
/// nativo do framework) usadas pelos endpoints de autenticação. Compartilhado
/// entre <c>Program.cs</c> (onde a policy é definida) e
/// <c>AuthController</c> (onde é aplicada via <c>[EnableRateLimiting]</c>).
/// </summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa, 5 requisições/minuto por IP — aplicada aos 3 endpoints
    /// sensíveis (<c>register</c>, <c>confirm-email</c>, <c>resend-verification</c>).
    /// </summary>
    public const string AuthEndpoints = "AuthEndpoints";
}
