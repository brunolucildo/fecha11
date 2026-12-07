namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Endereço completo a geocodificar (R11, spec 0006) — campos soltos, não o
/// <c>MatchLocation</c> do Domain, para a Application não depender de um
/// estado parcialmente construído da entidade.
/// </summary>
public sealed record GeocodingAddress(
    string Street,
    string Neighborhood,
    string City,
    string State,
    string ZipCode);

/// <summary>Coordenada resolvida pelo geocodificador.</summary>
public sealed record GeocodingResult(double Latitude, double Longitude);

/// <summary>
/// Resolve um endereço em coordenadas (R11, spec 0006). Duas implementações
/// (mesmo padrão de <c>IVerificationEmailSender</c>/<c>FakeVerificationEmailSender</c>):
/// <c>GoogleMapsAddressGeocoder</c> (fora de Development) e
/// <c>FakeAddressGeocoder</c> (Development/testes).
///
/// Devolve <c>null</c> quando o endereço não é encontrado (<c>ZERO_RESULTS</c>
/// — problema do endereço informado, mapeado para <c>400 address-not-geocoded</c>
/// pelo caso de uso). Lança <see cref="GeocodingUnavailableException"/> quando
/// a falha é do serviço (indisponibilidade, cota, timeout) — o caso de uso
/// deixa propagar para um <c>503 geocoding-unavailable</c>, nunca confundido
/// com endereço inválido.
/// </summary>
public interface IAddressGeocoder
{
    Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken);
}
