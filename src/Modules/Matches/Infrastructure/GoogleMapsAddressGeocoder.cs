using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Fecha11.Modules.Matches.Application;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Geocodificador real via Google Maps Geocoding API (R11, spec 0006) — usado
/// fora de <c>Development</c>. <c>HttpClient</c> tipado registrado contra a
/// interface (<c>AddHttpClient&lt;IAddressGeocoder, GoogleMapsAddressGeocoder&gt;</c>,
/// ver <c>Program.cs</c>), timeout de 5s, sem retry automático (geocodificação
/// é uma consulta idempotente — uma falha simplesmente devolve um erro
/// imediato ao organizador).
///
/// Mapeamento da resposta (campo <c>status</c> do corpo JSON — a API sempre
/// responde HTTP 200 em uso normal): <c>OK</c> → sucesso; <c>ZERO_RESULTS</c>
/// → devolve <c>null</c> (endereço não encontrado, R11); qualquer outro
/// status, erro HTTP ou timeout → <see cref="GeocodingUnavailableException"/>.
///
/// Logs (`.docs/OBSERVABILITY.md`): nunca a URL completa da requisição (tem
/// endereço + chave na query string) nem o endereço em si — só o nome da
/// integração e o tipo de falha (status da resposta, "timeout" ou "erro HTTP").
/// </summary>
public sealed class GoogleMapsAddressGeocoder(
    HttpClient httpClient,
    GoogleMapsGeocodingOptions options,
    ILogger<GoogleMapsAddressGeocoder> logger) : IAddressGeocoder
{
    public async Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken)
    {
        var fullAddress =
            $"{address.Street}, {address.Neighborhood}, {address.City} - {address.State}, {address.ZipCode}";

        var requestUri =
            $"geocode/json?address={Uri.EscapeDataString(fullAddress)}" +
            "&components=country:BR&region=br&language=pt-BR" +
            $"&key={Uri.EscapeDataString(options.ApiKey)}";

        GoogleGeocodingResponse? response;

        try
        {
            using var httpResponse = await httpClient.GetAsync(requestUri, cancellationToken);

            if (!httpResponse.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Google Maps Geocoding: falha, erro HTTP {StatusCode}.",
                    (int)httpResponse.StatusCode);
                throw new GeocodingUnavailableException("Google Maps Geocoding respondeu com erro HTTP.");
            }

            response = await httpResponse.Content.ReadFromJsonAsync<GoogleGeocodingResponse>(cancellationToken);
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Timeout do HttpClient (5s) — não um cancelamento externo.
            logger.LogWarning("Google Maps Geocoding: falha, timeout.");
            throw new GeocodingUnavailableException("Google Maps Geocoding não respondeu a tempo.", exception);
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning("Google Maps Geocoding: falha, erro de rede.");
            throw new GeocodingUnavailableException("Google Maps Geocoding falhou por erro de rede.", exception);
        }

        if (response is null)
        {
            logger.LogWarning("Google Maps Geocoding: falha, resposta vazia ou malformada.");
            throw new GeocodingUnavailableException("Google Maps Geocoding devolveu uma resposta vazia ou malformada.");
        }

        switch (response.Status)
        {
            case "OK":
                var location = response.Results?.FirstOrDefault()?.Geometry?.Location;
                if (location is null)
                {
                    logger.LogWarning("Google Maps Geocoding: falha, status OK sem coordenadas.");
                    throw new GeocodingUnavailableException("Google Maps Geocoding devolveu OK sem coordenadas.");
                }

                return new GeocodingResult(location.Lat, location.Lng);

            case "ZERO_RESULTS":
                return null;

            default:
                logger.LogWarning("Google Maps Geocoding: falha, status {Status}.", response.Status);
                throw new GeocodingUnavailableException($"Google Maps Geocoding devolveu o status {response.Status}.");
        }
    }

    private sealed class GoogleGeocodingResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("results")]
        public List<GoogleGeocodingResult>? Results { get; set; }
    }

    private sealed class GoogleGeocodingResult
    {
        [JsonPropertyName("geometry")]
        public GoogleGeocodingGeometry? Geometry { get; set; }
    }

    private sealed class GoogleGeocodingGeometry
    {
        [JsonPropertyName("location")]
        public GoogleGeocodingLocation? Location { get; set; }
    }

    private sealed class GoogleGeocodingLocation
    {
        [JsonPropertyName("lat")]
        public double Lat { get; set; }

        [JsonPropertyName("lng")]
        public double Lng { get; set; }
    }
}
