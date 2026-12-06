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
    /// Janela fixa, limite configurável (<c>RateLimiting:AuthEndpoints:PermitLimit</c>,
    /// default 5/min) por IP — aplicada aos 7 endpoints sensíveis a força
    /// bruta/verificação ou troca de credencial (<c>register</c>,
    /// <c>confirm-email</c>, <c>resend-verification</c>, <c>login</c>,
    /// <c>forgot-password</c>, <c>reset-password</c>, <c>change-password</c> —
    /// spec 0004). Nenhum deles usa <see cref="SessionMaintenance"/>, que é
    /// reservada a manutenção de sessão (<c>me</c>/<c>refresh</c>/<c>logout</c>),
    /// não verificação/troca de senha.
    /// </summary>
    public const string AuthEndpoints = "AuthEndpoints";

    /// <summary>
    /// Janela fixa, limite configurável (<c>RateLimiting:SessionMaintenance:PermitLimit</c>,
    /// default bem mais alto, ex. 30/min) por IP — aplicada a <c>me</c>,
    /// <c>refresh</c> e <c>logout</c> (spec 0003, ADR 0009): usuário legítimo
    /// chama isso toda vez que recarrega a página ou navega, não deve
    /// competir pelo mesmo orçamento restrito de força bruta de
    /// <see cref="AuthEndpoints"/>.
    /// </summary>
    public const string SessionMaintenance = "SessionMaintenance";
}
