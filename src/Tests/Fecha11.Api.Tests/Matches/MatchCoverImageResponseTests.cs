using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0015, Fatia 1 (`.plans/0015-match-image-upload-plan.md`): a capa passa a
/// ter origem persistida (`CoverImageSource`/`CoverImageKey`/`CoverPlaceId`) e
/// todo `coverImageUrl` sai de <see cref="CoverImageUrlBuilder"/>. Aqui só o
/// contrato de resposta (sem upload ainda): `Upload` vira URL do storage;
/// `None` e `GooglePlace` ficam no fallback em cards, listagem, preview e
/// criação/edição (a foto do Google só aparece nos detalhes, com atribuição).
/// </summary>
public sealed class MatchCoverImageResponseTests
{
    private const string Base = "https://cdn.example.test/storage/v1/object/public/covers";
    private const string Key = "matches/abc/11111111.jpg";
    private static readonly DateOnly DayBase = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1200);

    private static DateTimeOffset AtLocal(DateOnly day, int hour) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.FromHours(-3)).ToUniversalTime();

    // ---------------------------------------------------------------------
    // CoverImageUrlBuilder (sem banco)
    // ---------------------------------------------------------------------

    [Fact]
    public void Builder_uses_the_storage_url_only_for_upload_with_key_and_base()
    {
        var builder = new CoverImageUrlBuilder(new CoverImageUrlOptions(Base));

        Assert.Equal($"{Base}/{Key}", builder.Build(MatchCoverImageSource.Upload, Key));
    }

    [Fact]
    public void Builder_trims_a_trailing_slash_from_the_base()
    {
        var builder = new CoverImageUrlBuilder(new CoverImageUrlOptions($"{Base}/"));

        Assert.Equal($"{Base}/{Key}", builder.Build(MatchCoverImageSource.Upload, Key));
    }

    [Theory]
    [InlineData(MatchCoverImageSource.None, null)]
    [InlineData(MatchCoverImageSource.None, Key)]
    [InlineData(MatchCoverImageSource.GooglePlace, null)]
    [InlineData(MatchCoverImageSource.GooglePlace, Key)]
    [InlineData(MatchCoverImageSource.Upload, null)]
    [InlineData(MatchCoverImageSource.Upload, "")]
    public void Builder_falls_back_for_every_other_combination(MatchCoverImageSource source, string? key)
    {
        var builder = new CoverImageUrlBuilder(new CoverImageUrlOptions(Base));

        Assert.Equal(MatchCoverImage.FallbackUrl, builder.Build(source, key));
    }

    [Fact]
    public void Builder_falls_back_when_no_storage_base_is_configured()
    {
        var builder = new CoverImageUrlBuilder(new CoverImageUrlOptions(null));

        Assert.Equal(MatchCoverImage.FallbackUrl, builder.Build(MatchCoverImageSource.Upload, Key));
    }

    // ---------------------------------------------------------------------
    // Respostas (Postgres real)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Upload_cover_reaches_listing_details_and_preview_with_the_storage_url()
    {
        await using var factory = new MatchTestFactory();
        await using var configured = WithStorageBase(factory);
        using var client = configured.CreateClient();
        var email = UniqueEmail("cover-upload");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(configured, client, email);
            var day = DayBase.AddDays(1);
            var matchId = await InsertAsync(configured, userId, AtLocal(day, 10), MatchCoverImageSource.Upload, Key);

            var expected = $"{Base}/{Key}";
            Assert.Equal(expected, await ListedCoverAsync(client, token, day, matchId));

            var details = await GetJsonAsync(client, $"{MatchesPath}/{matchId}", token);
            Assert.Equal(expected, details.GetProperty("coverImageUrl").GetString());
            Assert.Equal("Upload", details.GetProperty("coverImageSource").GetString());

            var preview = await GetJsonAsync(client, $"{MatchesPath}/{matchId}/preview", null);
            Assert.Equal(expected, preview.GetProperty("coverImageUrl").GetString());
        }
        finally
        {
            await CleanupAsync(configured, email);
        }
    }

    [Fact]
    public async Task Google_place_cover_never_leaves_the_fallback_outside_the_details_screen()
    {
        await using var factory = new MatchTestFactory();
        await using var configured = WithStorageBase(factory);
        using var client = configured.CreateClient();
        var email = UniqueEmail("cover-google");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(configured, client, email);
            var day = DayBase.AddDays(2);
            var matchId = await InsertAsync(configured, userId, AtLocal(day, 10), MatchCoverImageSource.GooglePlace, null, "place-123");

            Assert.Equal(MatchCoverImage.FallbackUrl, await ListedCoverAsync(client, token, day, matchId));

            var details = await GetJsonAsync(client, $"{MatchesPath}/{matchId}", token);
            Assert.Equal(MatchCoverImage.FallbackUrl, details.GetProperty("coverImageUrl").GetString());
            Assert.Equal("GooglePlace", details.GetProperty("coverImageSource").GetString());

            // R14: o preview público (og:image) nunca devolve a foto do Google sem atribuição.
            var preview = await GetJsonAsync(client, $"{MatchesPath}/{matchId}/preview", null);
            Assert.Equal(MatchCoverImage.FallbackUrl, preview.GetProperty("coverImageUrl").GetString());
            Assert.DoesNotContain("place-123", preview.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            await CleanupAsync(configured, email);
        }
    }

    [Fact]
    public async Task Match_without_cover_keeps_the_fallback_and_source_none()
    {
        await using var factory = new MatchTestFactory();
        await using var configured = WithStorageBase(factory);
        using var client = configured.CreateClient();
        var email = UniqueEmail("cover-none");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(configured, client, email);
            var day = DayBase.AddDays(3);
            var matchId = await InsertAsync(configured, userId, AtLocal(day, 10), MatchCoverImageSource.None, null);

            Assert.Equal(MatchCoverImage.FallbackUrl, await ListedCoverAsync(client, token, day, matchId));
            var details = await GetJsonAsync(client, $"{MatchesPath}/{matchId}", token);
            Assert.Equal("None", details.GetProperty("coverImageSource").GetString());
        }
        finally
        {
            await CleanupAsync(configured, email);
        }
    }

    [Fact]
    public async Task Create_and_patch_responses_carry_the_cover_url_and_patch_preserves_the_cover_columns()
    {
        await using var factory = new MatchTestFactory();
        await using var configured = WithStorageBase(factory);
        using var client = configured.CreateClient();
        var email = UniqueEmail("cover-patch");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(configured, client, email);

            using var created = await PostMatchAsync(client, ValidBody(), token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            Assert.Equal(MatchCoverImage.FallbackUrl, createdJson.RootElement.GetProperty("coverImageUrl").GetString());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();

            using (var scope = configured.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<Match>().Where(m => m.Id == matchId).ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.CoverImageSource, MatchCoverImageSource.Upload)
                    .SetProperty(m => m.CoverImageKey, Key));
            }

            var patch = new HttpRequestMessage(HttpMethod.Patch, $"{MatchesPath}/{matchId}")
            {
                Content = JsonContent.Create(ValidBody()),
            };
            patch.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var patched = await client.SendAsync(patch);

            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
            using var patchedJson = JsonDocument.Parse(await patched.Content.ReadAsStringAsync());
            Assert.Equal($"{Base}/{Key}", patchedJson.RootElement.GetProperty("coverImageUrl").GetString());

            // A edição da partida nunca zera nem altera as colunas de capa.
            using var verify = configured.Services.CreateScope();
            var match = await verify.ServiceProvider.GetRequiredService<Fecha11DbContext>()
                .Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(MatchCoverImageSource.Upload, match.CoverImageSource);
            Assert.Equal(Key, match.CoverImageKey);
            Assert.Equal(userId, match.OrganizerId);
        }
        finally
        {
            await CleanupAsync(configured, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static WebApplicationFactory<Program> WithStorageBase(MatchTestFactory factory) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<CoverImageUrlOptions>();
            services.RemoveAll<CoverImageUrlBuilder>();
            services.AddSingleton(new CoverImageUrlOptions(Base));
            services.AddSingleton<CoverImageUrlBuilder>();
        }));

    private static async Task<Guid> InsertAsync(
        WebApplicationFactory<Program> factory,
        Guid organizerId,
        DateTimeOffset startsAt,
        MatchCoverImageSource source,
        string? key,
        string? placeId = null)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida da capa",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
            CoverImageSource = source,
            CoverImageKey = key,
            CoverPlaceId = placeId,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 10,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        });
        await db.SaveChangesAsync();
        return match.Id;
    }

    private static async Task<string?> ListedCoverAsync(HttpClient client, string token, DateOnly day, Guid matchId)
    {
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var json = await GetJsonAsync(client, $"{MatchesPath}?startsOnDate={date}&page=1&pageSize=50", token);
        var item = json.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("matchId").GetGuid() == matchId);
        return item.GetProperty("coverImageUrl").GetString();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}
