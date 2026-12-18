using System.Net;
using System.Text;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// <see cref="GooglePlacesImageProvider"/> sem rede (spec 0015, D7): sequência
/// busca → detalhes → media, chave só em header, validação de <c>photoUri</c> e de ids,
/// e a fronteira "não achou" (<c>null</c>) × "indisponível" (exceção).
/// </summary>
public sealed class GooglePlacesImageProviderTests
{
    private const string ApiKey = "chave-de-teste-nao-real-456";
    private const string PhotoName = "places/ChIJabc123/photos/AUc7tXyz_-9";

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubBudget(Func<string, bool>? allow = null) : IPlacesCallBudget
    {
        public List<string> Reserved { get; } = [];

        public Task<bool> TryReserveAsync(string kind, CancellationToken cancellationToken)
        {
            Reserved.Add(kind);
            return Task.FromResult(allow?.Invoke(kind) ?? true);
        }
    }

    private static GooglePlacesImageProvider Create(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond, out List<HttpRequestMessage> sent)
        => Create(respond, out sent, new StubBudget());

    private static GooglePlacesImageProvider Create(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respond,
        out List<HttpRequestMessage> sent,
        IPlacesCallBudget budget)
    {
        var requests = new List<HttpRequestMessage>();
        sent = requests;
        var handler = new StubHandler(r =>
        {
            requests.Add(r);
            return respond(r);
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://places.googleapis.com/"), Timeout = TimeSpan.FromSeconds(5) };
        return new GooglePlacesImageProvider(client, new GoogleMapsGeocodingOptions(ApiKey), budget, NullLogger<GooglePlacesImageProvider>.Instance);
    }

    private static Task<HttpResponseMessage> HappyPath(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        if (path == "/v1/places:searchText")
        {
            return Task.FromResult(Json("""{"places":[{"id":"ChIJabc123"}]}"""));
        }

        if (path == "/v1/places/ChIJabc123")
        {
            return Task.FromResult(Json($$"""{"photos":[{"name":"{{PhotoName}}","authorAttributions":[{"displayName":"Maria Souza","uri":"https://maps.google.com/maps/contrib/1","photoUri":"https://x"},{"displayName":"Sem Link","uri":"http://inseguro"}]}]}"""));
        }

        return Task.FromResult(Json("""{"name":"x","photoUri":"https://lh3.googleusercontent.com/p/abc=w800"}"""));
    }

    [Fact]
    public async Task Each_google_call_reserves_budget_of_its_own_kind_before_going_out()
    {
        var budget = new StubBudget();
        var provider = Create(HappyPath, out var sent, budget);

        await provider.FindByAddressAsync("Rua Augusta, 123, Consolação", CancellationToken.None);

        Assert.Equal([PlacesCallKind.Search, PlacesCallKind.Details, PlacesCallKind.Photo], budget.Reserved);
        Assert.Equal(3, sent.Count);
    }

    [Theory]
    [InlineData(PlacesCallKind.Search, 0)]
    [InlineData(PlacesCallKind.Details, 1)]
    [InlineData(PlacesCallKind.Photo, 2)]
    public async Task When_the_monthly_budget_is_exhausted_the_call_is_not_sent_and_the_service_is_unavailable(string exhausted, int callsThatGoOut)
    {
        var budget = new StubBudget(kind => kind != exhausted);
        var provider = Create(HappyPath, out var sent, budget);

        await Assert.ThrowsAsync<PlaceImageUnavailableException>(
            () => provider.FindByAddressAsync("Rua Augusta, 123, Consolação", CancellationToken.None));

        Assert.Equal(callsThatGoOut, sent.Count);
    }

    [Fact]
    public async Task Address_search_returns_the_first_photo_with_attributions_and_never_puts_the_key_in_the_url()
    {
        var provider = Create(HappyPath, out var sent);

        var image = await provider.FindByAddressAsync("Rua Augusta, 123, Consolação", CancellationToken.None);

        Assert.NotNull(image);
        Assert.Equal("ChIJabc123", image.PlaceId);
        Assert.Equal("https://lh3.googleusercontent.com/p/abc=w800", image.PhotoUri);
        Assert.Equal("Maria Souza", image.Attributions[0].DisplayName);
        Assert.Equal("https://maps.google.com/maps/contrib/1", image.Attributions[0].Uri);
        Assert.Null(image.Attributions[1].Uri); // http não é aceito como link
        Assert.Equal(3, sent.Count);
        Assert.All(sent, r =>
        {
            Assert.DoesNotContain(ApiKey, r.RequestUri!.ToString(), StringComparison.Ordinal);
            Assert.Equal(ApiKey, r.Headers.GetValues("X-Goog-Api-Key").Single());
        });
        Assert.Equal("places.id", sent[0].Headers.GetValues("X-Goog-FieldMask").Single());
        Assert.Equal("photos", sent[1].Headers.GetValues("X-Goog-FieldMask").Single());
        Assert.Equal($"/v1/{PhotoName}/media", sent[2].RequestUri!.AbsolutePath);
        Assert.Contains("skipHttpRedirect=true", sent[2].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Address_search_without_places_or_without_photos_returns_null()
    {
        var empty = Create(_ => Task.FromResult(Json("{}")), out _);
        Assert.Null(await empty.FindByAddressAsync("x", CancellationToken.None));

        var noPhotos = Create(
            r => Task.FromResult(r.RequestUri!.AbsolutePath == "/v1/places:searchText"
                ? Json("""{"places":[{"id":"ChIJabc123"}]}""")
                : Json("{}")),
            out _);
        Assert.Null(await noPhotos.FindByAddressAsync("x", CancellationToken.None));
    }

    [Theory]
    [InlineData("http://lh3.googleusercontent.com/p/abc")]
    [InlineData("https://evil.example.com/p/abc")]
    [InlineData("https://googleusercontent.com.evil.example/p/abc")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task Untrusted_photo_uri_is_never_returned(string photoUri)
    {
        var provider = Create(
            r => r.RequestUri!.AbsolutePath.EndsWith("/media", StringComparison.Ordinal)
                ? Task.FromResult(Json($$"""{"photoUri":"{{photoUri}}"}"""))
                : HappyPath(r),
            out _);

        await Assert.ThrowsAsync<PlaceImageUnavailableException>(() => provider.GetByPlaceIdAsync("ChIJabc123", CancellationToken.None));
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("a/b")]
    [InlineData("id?x=1")]
    [InlineData("")]
    public async Task Malformed_place_id_never_reaches_the_network(string placeId)
    {
        var provider = Create(HappyPath, out var sent);

        Assert.Null(await provider.GetByPlaceIdAsync(placeId, CancellationToken.None));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task Malformed_photo_name_is_treated_as_no_photo()
    {
        var provider = Create(
            r => Task.FromResult(r.RequestUri!.AbsolutePath.StartsWith("/v1/places/", StringComparison.Ordinal)
                ? Json("""{"photos":[{"name":"places/x/photos/../../secret"}]}""")
                : Json("{}")),
            out _);

        Assert.Null(await provider.GetByPlaceIdAsync("ChIJabc123", CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Http_errors_are_reported_as_unavailable(HttpStatusCode status)
    {
        var provider = Create(_ => Task.FromResult(Json("{}", status)), out _);

        await Assert.ThrowsAsync<PlaceImageUnavailableException>(() => provider.FindByAddressAsync("x", CancellationToken.None));
    }

    [Fact]
    public async Task Malformed_json_and_network_errors_are_reported_as_unavailable()
    {
        var bad = Create(_ => Task.FromResult(Json("não é json")), out _);
        await Assert.ThrowsAsync<PlaceImageUnavailableException>(() => bad.FindByAddressAsync("x", CancellationToken.None));

        var down = Create(_ => throw new HttpRequestException("sem rede"), out _);
        await Assert.ThrowsAsync<PlaceImageUnavailableException>(() => down.FindByAddressAsync("x", CancellationToken.None));
    }

    [Fact]
    public async Task Timeout_is_reported_as_unavailable()
    {
        var provider = Create(_ => throw new TaskCanceledException("timeout"), out _);

        await Assert.ThrowsAsync<PlaceImageUnavailableException>(() => provider.FindByAddressAsync("x", CancellationToken.None));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
