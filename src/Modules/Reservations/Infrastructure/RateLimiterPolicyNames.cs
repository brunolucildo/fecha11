namespace Fecha11.Modules.Reservations.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Reservations (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), <c>RateLimiting:PlayerStatistics:PermitLimit</c>
    /// (padrão 30/min): leitura das estatísticas de um jogador (spec 0022).
    /// </summary>
    public const string PlayerStatistics = "PlayerStatistics";
}
