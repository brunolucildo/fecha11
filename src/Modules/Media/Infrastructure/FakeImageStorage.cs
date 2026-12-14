using System.Collections.Concurrent;
using Fecha11.Shared.Contracts.Media;

namespace Fecha11.Modules.Media.Infrastructure;

/// <summary>
/// Storage em memória para Development/testes (mesmo padrão de
/// <c>FakeAddressGeocoder</c>). Os bytes são servidos por um endpoint só de
/// Development (<c>GET /api/v1/dev/images/{key}</c>), para a <c>&lt;img&gt;</c>
/// carregar nos E2E. Permite simular falha com <see cref="FailWith"/>.
/// </summary>
public sealed class FakeImageStorage : IImageStorage
{
    private readonly ConcurrentDictionary<string, StoredImage> _objects = new();

    /// <summary>Quando não nulo, toda operação lança <see cref="ImageStorageUnavailableException"/>.</summary>
    public string? FailWith { get; set; }

    public IReadOnlyCollection<string> Keys => _objects.Keys.ToArray();

    public Task PutAsync(
        string key,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken,
        TimeSpan? cacheMaxAge = null)
    {
        ThrowIfFailing();
        _objects[key] = new StoredImage(content.ToArray(), contentType, cacheMaxAge ?? IImageStorage.DefaultCacheMaxAge);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        ThrowIfFailing();
        _objects.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public StoredImage? TryGet(string key) => _objects.TryGetValue(key, out var stored) ? stored : null;

    private void ThrowIfFailing()
    {
        if (FailWith is not null)
        {
            throw new ImageStorageUnavailableException(FailWith);
        }
    }

    public sealed record StoredImage(byte[] Content, string ContentType, TimeSpan CacheMaxAge);
}
