using System.Net;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Media.Infrastructure;
using Fecha11.Shared.Contracts.Media;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Media;

/// <summary>
/// Spec 0015, Fatia 2: registro do storage no host — fail-closed fora de Development e
/// endpoint de dev que serve os bytes do fake.
/// </summary>
public sealed class ImageStorageHostTests
{
    private sealed class ProductionFactory(string? url, string? key, string? bucket) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RESEND_API_KEY", "re_teste_chave_falsa");
            builder.UseSetting("FRONTEND_URL", DefaultTestFrontendUrl);
            builder.UseSetting("SUPABASE_URL", url ?? "");
            builder.UseSetting("SUPABASE_STORAGE_KEY", key ?? "");
            builder.UseSetting("SUPABASE_STORAGE_BUCKET", bucket ?? "");
            UseDefaultVapidSettings(builder);
        }
    }

    [Theory]
    [InlineData(null, "k", "b")]
    [InlineData("", "k", "b")]
    [InlineData("http://proj.supabase.test", "k", "b")]
    [InlineData("https://proj.supabase.test?x=1", "k", "b")]
    [InlineData("https://proj.supabase.test", null, "b")]
    [InlineData("https://proj.supabase.test", "k", null)]
    [InlineData("https://proj.supabase.test", "k", "a/b")]
    public void Production_host_does_not_start_without_valid_supabase_settings(string? url, string? key, string? bucket)
    {
        using var factory = new ProductionFactory(url, key, bucket);

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("SUPABASE_URL", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_host_with_valid_settings_uses_supabase_storage()
    {
        using var factory = new ProductionFactory("https://proj.supabase.test/", "k", "match-covers");
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        Assert.IsType<SupabaseImageStorage>(scope.ServiceProvider.GetRequiredService<IImageStorage>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IImageSanitizer>());
        Assert.Equal(
            "https://proj.supabase.test/storage/v1/object/public/match-covers/matches/x/1.jpg",
            scope.ServiceProvider.GetRequiredService<Fecha11.Modules.Matches.Application.CoverImageUrlBuilder>()
                .Build(Fecha11.Modules.Matches.Domain.MatchCoverImageSource.Upload, "matches/x/1.jpg"));
    }

    [Fact]
    public async Task Development_serves_the_fake_storage_bytes_and_404_for_unknown_keys()
    {
        await using var factory = new Matches.MatchCreationTests.MatchTestFactory();
        using var client = factory.CreateClient();
        var fake = factory.Services.GetRequiredService<FakeImageStorage>();
        var key = $"matches/{Guid.NewGuid():N}/1.jpg";
        await fake.PutAsync(key, new byte[] { 0xFF, 0xD8, 0xFF, 0x01 }, "image/jpeg", CancellationToken.None);

        using var found = await client.GetAsync($"/api/v1/dev/images/{key}");
        using var missing = await client.GetAsync("/api/v1/dev/images/matches/nao/existe.jpg");

        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.Equal("image/jpeg", found.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0x01 }, await found.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.IsType<FakeImageStorage>(factory.Services.GetRequiredService<IImageStorage>());
    }
}
