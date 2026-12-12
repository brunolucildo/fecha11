namespace Fecha11.Modules.Matches.Application;

/// <summary>Atribuição obrigatória do autor da foto do Google (exibida junto da imagem).</summary>
public sealed record PlaceImageAttribution(string DisplayName, string? Uri);

/// <summary>
/// Foto de um local: <see cref="PhotoUri"/> é uma URL <b>temporária</b> do Google, só para exibir
/// (nunca persistida); só o <see cref="PlaceId"/> pode ser guardado (spec 0015, D7).
/// </summary>
public sealed record PlaceImage(string PlaceId, string PhotoUri, IReadOnlyList<PlaceImageAttribution> Attributions);

/// <summary>
/// Foto do local da partida via Google Places (spec 0015). <c>null</c> = nenhum local ou
/// nenhuma foto encontrados; falha do serviço lança <see cref="PlaceImageUnavailableException"/>.
/// </summary>
public interface IPlaceImageProvider
{
    /// <summary>Procura o local pelo endereço (só o endereço, nunca o nome da partida) e devolve a primeira foto.</summary>
    Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken);

    /// <summary>Busca de novo a foto (e a atribuição) de um <c>place_id</c> já escolhido.</summary>
    Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken);
}

/// <summary>Indisponibilidade do serviço de fotos (timeout, cota, erro HTTP, resposta inválida).</summary>
public sealed class PlaceImageUnavailableException : Exception
{
    public PlaceImageUnavailableException(string message)
        : base(message)
    {
    }

    public PlaceImageUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
