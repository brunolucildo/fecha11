namespace Fecha11.Modules.Reviews.Infrastructure;

/// <summary>
/// Policies de rate limiting do módulo Reviews (próprias, sem reaproveitar as de outros
/// módulos: regra de dependência, ADR 0003/0007).
/// </summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), <c>RateLimiting:ReviewMutations:PermitLimit</c>
    /// (padrão 10/min): enviar/editar avaliação (spec 0021).
    /// </summary>
    public const string ReviewMutations = "ReviewMutations";
}
