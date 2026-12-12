namespace Fecha11.Modules.Notifications.Infrastructure;

/// <summary>
/// Nomes das policies de rate limiting do módulo Notifications (próprias, sem reaproveitar
/// as de Identity/Matches: regra de dependência entre módulos, ADR 0003/0007).
/// </summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), <c>RateLimiting:PushSubscriptions:PermitLimit</c>
    /// (padrão 20/min): registrar/remover assinatura de push (spec 0020).
    /// </summary>
    public const string PushSubscriptions = "PushSubscriptions";
}
