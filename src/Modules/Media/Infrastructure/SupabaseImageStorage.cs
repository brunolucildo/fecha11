using System.Net;
using System.Net.Http.Headers;
using Fecha11.Shared.Contracts.Media;

namespace Fecha11.Modules.Media.Infrastructure;

/// <summary>Configuração do Supabase Storage (variáveis <c>SUPABASE_URL</c>, <c>SUPABASE_STORAGE_KEY</c>, <c>SUPABASE_STORAGE_BUCKET</c>).</summary>
public sealed record SupabaseStorageOptions(string Url, string ServiceKey, string Bucket)
{
    /// <summary>Base pública de leitura do bucket (bucket público), sem barra final.</summary>
    public string PublicBaseUrl => $"{Url.TrimEnd('/')}/storage/v1/object/public/{Bucket}";
}

/// <summary>
/// Supabase Storage via REST (sem SDK): <c>POST</c> e <c>DELETE</c> em
/// <c>/storage/v1/object/{bucket}/{chave}</c> com a chave de serviço. Sem retry
/// (o organizador tenta de novo na UI — R5); qualquer falha vira
/// <see cref="ImageStorageUnavailableException"/>. A chave de serviço nunca é logada.
/// </summary>
public sealed class SupabaseImageStorage(HttpClient httpClient, SupabaseStorageOptions options) : IImageStorage
{
    public async Task PutAsync(
        string key,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken,
        TimeSpan? cacheMaxAge = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ObjectPath(key))
        {
            Content = new ReadOnlyMemoryContent(content),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ServiceKey);
        // Chave nova a cada upload: o objeto é imutável; por padrão fica em cache por 1 ano.
        var maxAgeSeconds = (long)(cacheMaxAge ?? IImageStorage.DefaultCacheMaxAge).TotalSeconds;
        request.Headers.TryAddWithoutValidation("cache-control", $"max-age={maxAgeSeconds}");
        request.Headers.TryAddWithoutValidation("x-upsert", "false");

        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ImageStorageUnavailableException($"Supabase Storage recusou o upload (HTTP {(int)response.StatusCode}).");
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, ObjectPath(key));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ServiceKey);

        using var response = await SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            throw new ImageStorageUnavailableException($"Supabase Storage recusou a remoção (HTTP {(int)response.StatusCode}).");
        }
    }

    private string ObjectPath(string key) =>
        $"{options.Url.TrimEnd('/')}/storage/v1/object/{options.Bucket}/{key}";

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClient.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new ImageStorageUnavailableException("Supabase Storage indisponível.", ex);
        }
    }
}
