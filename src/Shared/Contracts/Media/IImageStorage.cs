namespace Fecha11.Shared.Contracts.Media;

/// <summary>
/// Contrato público (ADR 0003/0023) de armazenamento de imagens, usado pelo
/// módulo Matches para a capa da partida (spec 0015) sem referenciar o módulo
/// Media. Implementado por Media (Supabase Storage em produção, em memória em
/// Development/testes) e registrado pelo host.
/// </summary>
public interface IImageStorage
{
    /// <summary>
    /// Grava o objeto em <paramref name="key"/>. Nunca sobrescreve: a chave é nova a
    /// cada upload. Lança <see cref="ImageStorageUnavailableException"/> em qualquer
    /// falha do storage (rede, timeout, recusa).
    /// </summary>
    /// <param name="cacheMaxAge">
    /// Validade de cache do objeto (<c>cache-control: max-age</c>). <c>null</c> = 1 ano
    /// (<see cref="DefaultCacheMaxAge"/>), adequado a objetos imutáveis como a capa; a foto
    /// de perfil usa um valor curto para a remoção valer logo (spec 0034).
    /// </param>
    Task PutAsync(
        string key,
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken,
        TimeSpan? cacheMaxAge = null);

    /// <summary>Validade de cache padrão: 1 ano.</summary>
    public static readonly TimeSpan DefaultCacheMaxAge = TimeSpan.FromDays(365);

    /// <summary>
    /// Apaga o objeto. Chave inexistente conta como sucesso. Lança
    /// <see cref="ImageStorageUnavailableException"/> em falha do storage.
    /// </summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Falha do storage de imagens (indisponibilidade, timeout, recusa) — vira <c>503</c>.</summary>
public sealed class ImageStorageUnavailableException : Exception
{
    public ImageStorageUnavailableException(string message)
        : base(message)
    {
    }

    public ImageStorageUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
