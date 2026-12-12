namespace Fecha11.Modules.Achievements.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Achievements (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), <c>RateLimiting:Badges:PermitLimit</c> (padrão
    /// 30/min): abrir "Meus emblemas" avalia e concede (spec 0023), o que roda a agregação da spec 0022.
    /// </summary>
    public const string Badges = "Badges";
}
