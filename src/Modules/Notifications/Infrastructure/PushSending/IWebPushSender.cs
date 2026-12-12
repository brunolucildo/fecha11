namespace Fecha11.Modules.Notifications.Infrastructure.PushSending;

/// <summary>Destino de um push: assinatura de um dispositivo. O endpoint é segredo de capacidade: nunca vai para log.</summary>
public sealed record PushTarget(string Endpoint, string P256dh, string Auth);

/// <summary>Resultado classificado do envio a um dispositivo (spec 0020, plano A6).</summary>
public enum WebPushResult
{
    /// <summary>O serviço de push aceitou a mensagem (2xx).</summary>
    Sent = 0,

    /// <summary>404/410: a assinatura não existe mais; deve ser apagada.</summary>
    Gone = 1,

    /// <summary>400/401/403/413 e afins: recusa permanente, repetir não adianta.</summary>
    Permanent = 2,

    /// <summary>429, 5xx, timeout ou erro de rede: pode funcionar depois.</summary>
    Transient = 3,
}

/// <summary>
/// Envio de um push a um dispositivo. Nunca lança por falha de envio (devolve o
/// <see cref="WebPushResult"/>); só propaga cancelamento.
/// </summary>
public interface IWebPushSender
{
    Task<WebPushResult> SendAsync(PushTarget target, string payloadJson, CancellationToken cancellationToken);
}
