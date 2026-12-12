namespace Fecha11.Modules.Groups.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Groups (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Convidar por e-mail/nome exato (spec 0024): 5/min por usuário (IP como fallback), configurável em
    /// <c>RateLimiting:GroupInvites:PermitLimit</c>, contra enumeração de contas.
    /// </summary>
    public const string GroupInvites = "GroupInvites";
}
