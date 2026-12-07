namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Falha do serviço de geocodificação (indisponibilidade, cota, timeout,
/// resposta <c>REQUEST_DENIED</c>/<c>OVER_QUERY_LIMIT</c>/<c>UNKNOWN_ERROR</c>,
/// erro HTTP 5xx) — nunca confundida com "endereço não encontrado"
/// (<c>ZERO_RESULTS</c>, que <see cref="IAddressGeocoder.GeocodeAsync"/>
/// resolve devolvendo <c>null</c>, não lançando). O caso de uso que chama o
/// geocodificador deixa esta exceção propagar; o controller a traduz em
/// <c>503 geocoding-unavailable</c>.
/// </summary>
public sealed class GeocodingUnavailableException : Exception
{
    public GeocodingUnavailableException(string message)
        : base(message)
    {
    }

    public GeocodingUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
