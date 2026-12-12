namespace Fecha11.Modules.Chat.Infrastructure;

/// <summary>Nomes das policies de rate limiting do módulo Chat (próprias; ADR 0003/0007).</summary>
public static class RateLimiterPolicyNames
{
    /// <summary>Janela fixa por usuário, <c>RateLimiting:ChatMessages:PermitLimit</c> (padrão 20/min): envio de mensagem (spec 0026).</summary>
    public const string ChatMessages = "ChatMessages";

    /// <summary>Janela fixa por usuário, <c>RateLimiting:ChatReads:PermitLimit</c> (padrão 60/min): leitura/polling do chat (spec 0026).</summary>
    public const string ChatReads = "ChatReads";
}
