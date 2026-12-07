using Fecha11.Modules.Matches.Application;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Geocodificador fake, registrado em <c>Development</c> e usado
/// automaticamente pelos testes de integração via <c>WebApplicationFactory</c>
/// — devolve sempre uma coordenada fixa determinística (região metropolitana
/// de São Paulo), sem chamada de rede; não exige <c>GOOGLE_MAPS_API_KEY</c>
/// para rodar localmente/CI.
///
/// Testes que precisam exercitar "sem resultado"/"serviço indisponível" (R11)
/// substituem <see cref="IAddressGeocoder"/> por um stub próprio via
/// <c>ConfigureTestServices</c> (mesmo padrão já usado em
/// <c>PasswordResetTests.cs</c>), em vez de alterar este comportamento
/// compartilhado.
/// </summary>
public sealed class FakeAddressGeocoder : IAddressGeocoder
{
    public static readonly GeocodingResult FixedResult = new(Latitude: -23.5505, Longitude: -46.6333);

    public Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken) =>
        Task.FromResult<GeocodingResult?>(FixedResult);

    /// <summary>
    /// Busca manual (R2, spec 0008 — fatia 1b): devolve sempre
    /// <see cref="FixedResult"/>, sem chamada de rede — mesmo comportamento
    /// fixo de <see cref="GeocodeAsync"/>, sem mudá-lo (plano, "Decisões":
    /// testes de 0006 dependem do valor fixo).
    /// </summary>
    public Task<GeocodingResult?> GeocodeFreeTextAsync(string query, CancellationToken cancellationToken) =>
        Task.FromResult<GeocodingResult?>(FixedResult);
}
