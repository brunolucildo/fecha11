using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Escolha do geocodificador e da foto do local em <c>Development</c>: o padrão é o fake (todas
/// as partidas locais na mesma coordenada); <c>Geocoding:Provider=Google</c>
/// é opt-in e exige <c>GOOGLE_MAPS_API_KEY</c>. Fora de Development segue
/// sempre o Google (coberto por
/// <c>MatchCreationTests.Host_fails_to_start_outside_development_without_google_maps_api_key</c>).
/// </summary>
public sealed class GeocodingProviderSelectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Fake")]
    [InlineData("fake")]
    public async Task Development_uses_the_fake_geocoder_unless_google_is_opted_in(string? provider)
    {
        await using var factory = new GeocodingTestFactory(provider, VerificationTestHelpers.DefaultTestGoogleMapsApiKey);
        using var _ = factory.CreateClient();

        Assert.IsType<FakeAddressGeocoder>(factory.Services.GetRequiredService<IAddressGeocoder>());
    }

    [Theory]
    [InlineData("Google")]
    [InlineData("google")]
    public async Task Development_with_google_opt_in_uses_the_google_geocoder_and_keeps_the_fake_place_image(string provider)
    {
        await using var factory = new GeocodingTestFactory(provider, VerificationTestHelpers.DefaultTestGoogleMapsApiKey);
        using var _ = factory.CreateClient();

        Assert.IsType<GoogleMapsAddressGeocoder>(factory.Services.GetRequiredService<IAddressGeocoder>());
        Assert.IsType<FakePlaceImageProvider>(factory.Services.GetRequiredService<IPlaceImageProvider>());
    }

    [Fact]
    public async Task Development_with_google_opt_in_fails_to_start_without_the_api_key()
    {
        await using var factory = new GeocodingTestFactory("Google", googleMapsApiKey: "");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("GOOGLE_MAPS_API_KEY", exception.ToString());
    }

    [Fact]
    public async Task Development_rejects_an_unknown_geocoding_provider()
    {
        await using var factory = new GeocodingTestFactory("Mapbox", VerificationTestHelpers.DefaultTestGoogleMapsApiKey);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("Geocoding:Provider", exception.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Fake")]
    public async Task Development_uses_the_fake_place_image_unless_google_is_opted_in(string? placeImageProvider)
    {
        await using var factory = new GeocodingTestFactory(
            "", VerificationTestHelpers.DefaultTestGoogleMapsApiKey, placeImageProvider);
        using var _ = factory.CreateClient();

        Assert.IsType<FakePlaceImageProvider>(factory.Services.GetRequiredService<IPlaceImageProvider>());
    }

    [Theory]
    [InlineData("Google")]
    [InlineData("google")]
    public async Task Development_with_place_image_opt_in_uses_google_places_and_keeps_the_fake_geocoder(string provider)
    {
        await using var factory = new GeocodingTestFactory(
            "", VerificationTestHelpers.DefaultTestGoogleMapsApiKey, provider);
        using var _ = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        Assert.IsType<GooglePlacesImageProvider>(scope.ServiceProvider.GetRequiredService<IPlaceImageProvider>());
        Assert.IsType<FakeAddressGeocoder>(factory.Services.GetRequiredService<IAddressGeocoder>());
    }

    [Fact]
    public async Task Development_with_place_image_opt_in_fails_to_start_without_the_api_key()
    {
        await using var factory = new GeocodingTestFactory("", googleMapsApiKey: "", placeImageProvider: "Google");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("GOOGLE_MAPS_API_KEY", exception.ToString());
    }

    [Fact]
    public async Task Development_rejects_an_unknown_place_image_provider()
    {
        await using var factory = new GeocodingTestFactory(
            "", VerificationTestHelpers.DefaultTestGoogleMapsApiKey, "Mapbox");

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("PlaceImages:Provider", exception.ToString());
    }

    /// <summary>
    /// Host em Development com o provedor fixado por teste — sempre define
    /// <c>Geocoding:Provider</c> (inclusive vazio), para um valor guardado em
    /// user-secrets na máquina de quem roda os testes nunca vazar para cá.
    /// </summary>
    private sealed class GeocodingTestFactory(
        string? provider, string googleMapsApiKey, string? placeImageProvider = null)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", VerificationTestHelpers.DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", googleMapsApiKey);
            builder.UseSetting("Geocoding:Provider", provider ?? string.Empty);
            builder.UseSetting("PlaceImages:Provider", placeImageProvider ?? string.Empty);
        }
    }
}
