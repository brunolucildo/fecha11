using System.Net;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Notifications.Infrastructure.PushSending;

/// <summary>
/// Envio real (spec 0020, ADR 0024) com <c>Lib.Net.Http.WebPush</c>: criptografia
/// <c>aes128gcm</c> (RFC 8291) e VAPID (RFC 8292). O <see cref="HttpClient"/> vem
/// de <see cref="IHttpClientFactory"/> (cliente nomeado <see cref="HttpClientName"/>:
/// sem redirecionamento, timeout de 10 s). Nunca registra endpoint, chaves nem
/// resposta do serviço.
/// </summary>
public sealed class LibWebPushSender(
    IHttpClientFactory httpClientFactory,
    PushOptions options,
    ILogger<LibWebPushSender> logger) : IWebPushSender
{
    public const string HttpClientName = "web-push";

    private static readonly int TimeToLiveSeconds = (int)TimeSpan.FromHours(6).TotalSeconds;

    public async Task<WebPushResult> SendAsync(PushTarget target, string payloadJson, CancellationToken cancellationToken)
    {
        var subscription = new PushSubscription { Endpoint = target.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, target.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, target.Auth);

        var client = new PushServiceClient(httpClientFactory.CreateClient(HttpClientName))
        {
            DefaultAuthentication = new VapidAuthentication(options.PublicKey, options.PrivateKey) { Subject = options.Subject },
        };
        var message = new PushMessage(payloadJson)
        {
            TimeToLive = TimeToLiveSeconds,
            Urgency = PushMessageUrgency.Normal,
        };

        try
        {
            await client.RequestPushMessageDeliveryAsync(subscription, message, cancellationToken);
            return WebPushResult.Sent;
        }
        catch (PushServiceClientException exception)
        {
            return Classify(exception.StatusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("Falha de rede ao enviar push ({ExceptionType}).", exception.GetType().Name);
            return WebPushResult.Transient;
        }
    }

    public static WebPushResult Classify(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone => WebPushResult.Gone,
        HttpStatusCode.TooManyRequests => WebPushResult.Transient,
        HttpStatusCode.RequestTimeout => WebPushResult.Transient,
        >= HttpStatusCode.InternalServerError => WebPushResult.Transient,
        >= HttpStatusCode.BadRequest => WebPushResult.Permanent,
        // 3xx (redirect bloqueado) e qualquer outro inesperado: não repetir.
        _ => WebPushResult.Permanent,
    };
}
