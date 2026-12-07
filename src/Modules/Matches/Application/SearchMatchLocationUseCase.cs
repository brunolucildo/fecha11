namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="SearchMatchLocationUseCase"/>.</summary>
public enum SearchMatchLocationOutcome
{
    Found,
    NotFound,
}

/// <summary>
/// Dados de entrada de <see cref="SearchMatchLocationUseCase.ExecuteAsync"/> —
/// <c>Address</c> já validado (3–200 caracteres após trim) e trimado pelo
/// controller antes de chegar aqui (plano 0008, "Busca manual e
/// geocodificação": validação sem chamar o geocodificador).
/// </summary>
public sealed record SearchMatchLocationInput(string Address);

/// <summary>
/// Resultado de <see cref="SearchMatchLocationUseCase.ExecuteAsync"/> — o
/// controller traduz em <c>IActionResult</c>/Problem Details, nunca decide
/// regra de negócio.
/// </summary>
public sealed class SearchMatchLocationResult
{
    private SearchMatchLocationResult(SearchMatchLocationOutcome outcome, GeocodingResult? location)
    {
        Outcome = outcome;
        Location = location;
    }

    public SearchMatchLocationOutcome Outcome { get; }

    public GeocodingResult? Location { get; }

    public static SearchMatchLocationResult Found(GeocodingResult location) =>
        new(SearchMatchLocationOutcome.Found, location);

    public static SearchMatchLocationResult NotFound() =>
        new(SearchMatchLocationOutcome.NotFound, null);
}

/// <summary>
/// Caso de uso de busca manual de endereço (R2, spec 0008 — fatia 1b):
/// geocodifica texto livre via <see cref="IAddressGeocoder.GeocodeFreeTextAsync"/>
/// para que o front use o ponto resolvido como referência de raio/distância
/// em <c>GET /api/v1/matches</c>. Mesmo padrão de propagação de
/// <see cref="GeocodingUnavailableException"/> de <see cref="CreateMatchUseCase"/>
/// — não capturada aqui, propaga para o controller (<c>503 geocoding-unavailable</c>).
/// </summary>
public sealed class SearchMatchLocationUseCase(IAddressGeocoder addressGeocoder)
{
    public async Task<SearchMatchLocationResult> ExecuteAsync(SearchMatchLocationInput input, CancellationToken cancellationToken)
    {
        var geocodingResult = await addressGeocoder.GeocodeFreeTextAsync(input.Address, cancellationToken);

        return geocodingResult is null
            ? SearchMatchLocationResult.NotFound()
            : SearchMatchLocationResult.Found(geocodingResult);
    }
}
