namespace Fecha11.Modules.Messages.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Messages (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>Janela fixa por usuário, <c>RateLimiting:DmMessages:PermitLimit</c> (padrão 20/min): envio de mensagem direta (spec 0027).</summary>
    public const string DmMessages = "DmMessages";

    /// <summary>Janela fixa por usuário, <c>RateLimiting:DmReads:PermitLimit</c> (padrão 60/min): lista e leitura/polling (spec 0027).</summary>
    public const string DmReads = "DmReads";

    /// <summary>Janela fixa por usuário, <c>RateLimiting:DmActions:PermitLimit</c> (padrão 10/min): iniciar, bloquear, desbloquear e denunciar (spec 0027).</summary>
    public const string DmActions = "DmActions";
}
