using System.Net;
using System.Net.Http;
using System.Text;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Testes isolados de <see cref="GoogleMapsAddressGeocoder"/> (spec 0006,
/// fatia 1): sem Postgres e sem rede — o <c>HttpClient</c> usa um
/// <see cref="StubHandler"/> que devolve respostas prontas. Cobre o mapeamento
/// do campo <c>status</c>, a ordem lat/lng, a query da requisição e a
/// fronteira entre "endereço não encontrado" (null) e "serviço indisponível"
/// (<see cref="GeocodingUnavailableException"/>).
/// </summary>
public sealed class GoogleMapsAddressGeocoderTests
{
    private const string TestApiKey = "chave-de-teste-nao-real-123";

    private static readonly GeocodingAddress Address = new(
        Street: "Rua Augusta, 123",
        Neighborhood: "Consolação",
        City: "São Paulo",
        State: "SP",
        ZipCode: "01305000");

    private const string OkBody =
        """{"status":"OK","results":[{"geometry":{"location":{"lat":-23.5613,"lng":-46.6560}}}]}""";

    [Fact]
    public async Task Status_OK_maps_latitude_and_longitude_without_swapping()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(OkBody)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        var result = await geocoder.GeocodeAsync(Address, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(-23.5613, result.Latitude);
        Assert.Equal(-46.6560, result.Longitude);
    }

    [Fact]
    public async Task Status_ZERO_RESULTS_returns_null()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse("""{"status":"ZERO_RESULTS","results":[]}""")));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        var result = await geocoder.GeocodeAsync(Address, CancellationToken.None);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("REQUEST_DENIED")]
    [InlineData("OVER_QUERY_LIMIT")]
    [InlineData("UNKNOWN_ERROR")]
    public async Task Service_level_status_throws_geocoding_unavailable(string status)
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromResult(JsonResponse($$"""{"status":"{{status}}","results":[]}""")));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeAsync(Address, CancellationToken.None));
    }

    [Fact]
    public async Task Http_500_throws_geocoding_unavailable()
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeAsync(Address, CancellationToken.None));
    }

    [Fact]
    public async Task Timeout_throws_geocoding_unavailable()
    {
        // O handler espera até ser cancelado pelo timeout do HttpClient (50 ms).
        using var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse(OkBody);
        });
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromMilliseconds(50));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeAsync(Address, CancellationToken.None));
    }

    [Fact]
    public async Task Request_carries_country_region_language_and_configured_key()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(OkBody)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await geocoder.GeocodeAsync(Address, CancellationToken.None);

        var requestUri = handler.LastRequestUri;
        Assert.NotNull(requestUri);
        Assert.Equal("/geocode/json", requestUri.AbsolutePath);

        var query = requestUri.Query;
        Assert.Contains("components=country:BR", query, StringComparison.Ordinal);
        Assert.Contains("region=br", query, StringComparison.Ordinal);
        Assert.Contains("language=pt-BR", query, StringComparison.Ordinal);
        Assert.Contains($"key={TestApiKey}", query, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------
    // GeocodeFreeTextAsync (busca manual, spec 0008 — fatia 1b): mesmos
    // casos de GeocodeAsync, com texto livre no lugar do endereço estruturado.
    // -----------------------------------------------------------------

    private const string FreeTextQuery = "Av. Paulista, 1578, São Paulo";

    [Fact]
    public async Task FreeText_Status_OK_maps_latitude_and_longitude_without_swapping()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(OkBody)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        var result = await geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(-23.5613, result.Latitude);
        Assert.Equal(-46.6560, result.Longitude);
    }

    [Fact]
    public async Task FreeText_Status_ZERO_RESULTS_returns_null()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse("""{"status":"ZERO_RESULTS","results":[]}""")));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        var result = await geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("REQUEST_DENIED")]
    [InlineData("OVER_QUERY_LIMIT")]
    [InlineData("UNKNOWN_ERROR")]
    public async Task FreeText_Service_level_status_throws_geocoding_unavailable(string status)
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromResult(JsonResponse($$"""{"status":"{{status}}","results":[]}""")));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None));
    }

    [Fact]
    public async Task FreeText_Http_500_throws_geocoding_unavailable()
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None));
    }

    [Fact]
    public async Task FreeText_Timeout_throws_geocoding_unavailable()
    {
        using var handler = new StubHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return JsonResponse(OkBody);
        });
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromMilliseconds(50));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await Assert.ThrowsAsync<GeocodingUnavailableException>(() => geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None));
    }

    [Fact]
    public async Task FreeText_Request_sends_the_free_text_query_directly_not_the_structured_address()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(OkBody)));
        using var httpClient = CreateHttpClient(handler, TimeSpan.FromSeconds(5));
        var geocoder = new GoogleMapsAddressGeocoder(httpClient, new GoogleMapsGeocodingOptions(TestApiKey), NullLogger<GoogleMapsAddressGeocoder>.Instance);

        await geocoder.GeocodeFreeTextAsync(FreeTextQuery, CancellationToken.None);

        var requestUri = handler.LastRequestUri;
        Assert.NotNull(requestUri);
        Assert.Equal("/geocode/json", requestUri.AbsolutePath);

        // O texto livre vai na query, escapado uma única vez (espaço e vírgula),
        // sem a montagem "rua, bairro, cidade - UF, CEP" do endereço estruturado.
        var addressParam = requestUri.Query
            .TrimStart('?')
            .Split('&')
            .Single(part => part.StartsWith("address=", StringComparison.Ordinal));
        Assert.Equal("address=" + Uri.EscapeDataString(FreeTextQuery), addressParam);
        Assert.DoesNotContain("Rua%20Augusta", requestUri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("01305000", requestUri.Query, StringComparison.Ordinal);

        // Mesmos parâmetros fixos (país, região, idioma, chave) de GeocodeAsync.
        Assert.Contains("components=country:BR", requestUri.Query, StringComparison.Ordinal);
        Assert.Contains("region=br", requestUri.Query, StringComparison.Ordinal);
        Assert.Contains("language=pt-BR", requestUri.Query, StringComparison.Ordinal);
        Assert.Contains($"key={TestApiKey}", requestUri.Query, StringComparison.Ordinal);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpClient CreateHttpClient(HttpMessageHandler handler, TimeSpan timeout) => new(handler)
    {
        BaseAddress = new Uri("https://maps.googleapis.com/"),
        Timeout = timeout,
    };

    /// <summary>Handler de teste: devolve a resposta prescrita e guarda a última URI pedida. Nunca toca a rede.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            return respond(request, cancellationToken);
        }
    }
}
