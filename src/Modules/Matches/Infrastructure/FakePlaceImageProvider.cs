using Fecha11.Modules.Matches.Application;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Provedor fake de foto do local (Development e testes): sem rede e sem chave. Endereço que
/// contém <c>SEM-FOTO</c> não acha nada; os demais devolvem sempre a mesma foto de mentira, com
/// atribuição, cujo <c>place_id</c> deriva do texto do endereço. Testes de "indisponível"
/// substituem <see cref="IPlaceImageProvider"/> via <c>ConfigureTestServices</c>.
/// </summary>
public sealed class FakePlaceImageProvider : IPlaceImageProvider
{
    public const string NoPhotoMarker = "SEM-FOTO";
    public const string FakePhotoUri = "https://lh3.googleusercontent.com/place-photos/fecha11-fake-photo";

    public Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken)
    {
        if (addressQuery.Contains(NoPhotoMarker, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult<PlaceImage?>(null);
        }

        var placeId = $"fake-place-{Math.Abs(addressQuery.Aggregate(17, (acc, c) => unchecked((acc * 31) + c)))}";
        return GetByPlaceIdAsync(placeId, cancellationToken);
    }

    public Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken) =>
        Task.FromResult<PlaceImage?>(new PlaceImage(
            placeId,
            FakePhotoUri,
            [new PlaceImageAttribution("Fulano de Tal", "https://maps.google.com/maps/contrib/fake")]));
}
