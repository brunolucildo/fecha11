using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Fecha11.Modules.Matches.Application;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Foto do local via Google Places API (New) — usado fora de <c>Development</c> (spec 0015, D7).
/// Três chamadas curtas: <c>places:searchText</c> (só o endereço), <c>places/{id}</c> com a máscara
/// <c>photos</c> (primeira foto + <c>authorAttributions</c>) e <c>{photo.name}/media</c> com
/// <c>skipHttpRedirect=true</c> (URL temporária). A chave vai no header <c>X-Goog-Api-Key</c>
/// (nunca na URL, que pode ir parar em logs); timeout de 5 s, sem retry, sem seguir redirects.
/// O <c>photoUri</c> só é devolvido se for https de um host do Google. Logs: só o tipo da falha,
/// nunca endereço, chave ou URL.
/// </summary>
public sealed partial class GooglePlacesImageProvider(
    HttpClient httpClient,
    GoogleMapsGeocodingOptions options,
    IPlacesCallBudget budget,
    ILogger<GooglePlacesImageProvider> logger) : IPlaceImageProvider
{
    [GeneratedRegex("^[A-Za-z0-9_-]{1,300}$")]
    private static partial Regex PlaceIdPattern();

    [GeneratedRegex("^places/[A-Za-z0-9_-]{1,300}/photos/[A-Za-z0-9_-]{1,2000}$")]
    private static partial Regex PhotoNamePattern();

    public async Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken)
    {
        var search = await SendAsync<SearchResponse>(
            PlacesCallKind.Search,
            HttpMethod.Post,
            "v1/places:searchText",
            "places.id",
            new StringContent(
                JsonSerializer.Serialize(new { textQuery = addressQuery, languageCode = "pt-BR", regionCode = "BR", pageSize = 1 }),
                Encoding.UTF8,
                "application/json"),
            cancellationToken);

        var placeId = search?.Places?.FirstOrDefault()?.Id;
        return placeId is null || !PlaceIdPattern().IsMatch(placeId)
            ? null
            : await GetByPlaceIdAsync(placeId, cancellationToken);
    }

    public async Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken)
    {
        if (!PlaceIdPattern().IsMatch(placeId))
        {
            return null;
        }

        var details = await SendAsync<DetailsResponse>(
            PlacesCallKind.Details,
            HttpMethod.Get,
            $"v1/places/{placeId}?languageCode=pt-BR",
            "photos",
            null,
            cancellationToken);

        var photo = details?.Photos?.FirstOrDefault();
        if (photo?.Name is not { } photoName || !PhotoNamePattern().IsMatch(photoName))
        {
            return null;
        }

        var media = await SendAsync<MediaResponse>(
            PlacesCallKind.Photo,
            HttpMethod.Get,
            $"v1/{photoName}/media?maxWidthPx=800&skipHttpRedirect=true",
            null,
            null,
            cancellationToken);

        if (!IsTrustedPhotoUri(media?.PhotoUri))
        {
            logger.LogWarning("Google Places: photoUri ausente ou fora do esperado.");
            throw new PlaceImageUnavailableException("Google Places devolveu um photoUri inválido.");
        }

        var attributions = (photo.AuthorAttributions ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.DisplayName))
            .Take(5)
            .Select(a => new PlaceImageAttribution(
                a.DisplayName!.Trim()[..Math.Min(a.DisplayName.Trim().Length, 200)],
                Uri.TryCreate(a.Uri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : null))
            .ToList();

        return new PlaceImage(placeId, media!.PhotoUri!, attributions);
    }

    private static bool IsTrustedPhotoUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".google.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".googleapis.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".ggpht.com", StringComparison.OrdinalIgnoreCase));

    private async Task<T?> SendAsync<T>(
        string callKind,
        HttpMethod method,
        string relativeUri,
        string? fieldMask,
        HttpContent? content,
        CancellationToken cancellationToken)
        where T : class
    {
        // Teto mensal (sempre abaixo da franquia gratuita): sem reserva, o Google nem é chamado.
        if (!await budget.TryReserveAsync(callKind, cancellationToken))
        {
            throw new PlaceImageUnavailableException("Teto mensal de chamadas à Places API atingido.");
        }

        using var request = new HttpRequestMessage(method, relativeUri) { Content = content };
        request.Headers.Add("X-Goog-Api-Key", options.ApiKey);
        if (fieldMask is not null)
        {
            request.Headers.Add("X-Goog-FieldMask", fieldMask);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Google Places: falha, erro HTTP {StatusCode}.", (int)response.StatusCode);
                throw new PlaceImageUnavailableException("Google Places respondeu com erro HTTP.");
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Google Places: falha, timeout.");
            throw new PlaceImageUnavailableException("Google Places não respondeu a tempo.", ex);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning("Google Places: falha, erro de rede.");
            throw new PlaceImageUnavailableException("Google Places falhou por erro de rede.", ex);
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Google Places: falha, resposta malformada.");
            throw new PlaceImageUnavailableException("Google Places devolveu uma resposta malformada.", ex);
        }
    }

    private sealed class SearchResponse
    {
        [JsonPropertyName("places")]
        public List<SearchPlace>? Places { get; set; }
    }

    private sealed class SearchPlace
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }
    }

    private sealed class DetailsResponse
    {
        [JsonPropertyName("photos")]
        public List<PhotoItem>? Photos { get; set; }
    }

    private sealed class PhotoItem
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("authorAttributions")]
        public List<AuthorAttribution>? AuthorAttributions { get; set; }
    }

    private sealed class AuthorAttribution
    {
        [JsonPropertyName("displayName")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("uri")]
        public string? Uri { get; set; }
    }

    private sealed class MediaResponse
    {
        [JsonPropertyName("photoUri")]
        public string? PhotoUri { get; set; }
    }
}
