using System.Collections.Concurrent;

namespace Fecha11.Modules.Notifications.Infrastructure.PushSending;

/// <summary>Push capturado pelo <see cref="FakeWebPushSender"/>.</summary>
public sealed record SentWebPush(PushTarget Target, string PayloadJson);

/// <summary>
/// Fake de desenvolvimento e testes (spec 0020), registrado só em <c>Development</c>.
/// Guarda em memória os pushes "enviados"; <see cref="FailWith"/> decide o
/// resultado por destino, para os testes de falha por dispositivo.
/// </summary>
public sealed class FakeWebPushSender : IWebPushSender
{
    private readonly ConcurrentQueue<SentWebPush> _sent = new();

    /// <summary>Quando definido, devolve o resultado do envio ao destino (padrão: <see cref="WebPushResult.Sent"/>).</summary>
    public Func<PushTarget, WebPushResult>? FailWith { get; set; }

    public Task<WebPushResult> SendAsync(PushTarget target, string payloadJson, CancellationToken cancellationToken)
    {
        var result = FailWith?.Invoke(target) ?? WebPushResult.Sent;
        if (result == WebPushResult.Sent)
        {
            _sent.Enqueue(new SentWebPush(target, payloadJson));
        }

        return Task.FromResult(result);
    }

    public IReadOnlyList<SentWebPush> GetAll() => _sent.ToArray();

    public IReadOnlyList<SentWebPush> GetForEndpoint(string endpoint) =>
        _sent.Where(push => push.Target.Endpoint == endpoint).ToArray();

    public void Clear()
    {
        while (_sent.TryDequeue(out _))
        {
        }
    }
}
