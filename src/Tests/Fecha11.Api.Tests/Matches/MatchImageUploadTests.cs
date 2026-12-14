using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Media.Infrastructure;
using Fecha11.Shared.Contracts.Media;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0015, Fatia 3 (`.plans/0015-match-image-upload-plan.md`, R1, R2, R5–R10, R12, R13):
/// `POST`/`DELETE /api/v1/matches/{id}/image` contra Postgres real e o
/// <see cref="FakeImageStorage"/> (Development). Ordem de checagens `404 → 403 → 409 → 400`,
/// EXIF removido de ponta a ponta, troca por compare-and-set e limpeza do objeto antigo.
/// </summary>
public sealed class MatchImageUploadTests
{
    internal static string ImagePath(Guid matchId) => $"{MatchesPath}/{matchId}/image";

    internal static byte[] Jpeg(int w = 120, int h = 80, bool withExifGps = false)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.SeaGreen);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = data.ToArray();
        if (!withExifGps)
        {
            return jpeg;
        }

        var tiff = new List<byte>
        {
            0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, 0x00, 0x01,
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        };
        tiff.AddRange(Encoding.ASCII.GetBytes("GPSLatitude-23.5505"));
        var payload = new List<byte>(Encoding.ASCII.GetBytes("Exif\0\0"));
        payload.AddRange(tiff);
        var length = payload.Count + 2;
        var result = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length };
        result.AddRange(payload);
        result.AddRange(jpeg.Skip(2));
        return result.ToArray();
    }

    internal static HttpRequestMessage Upload(Guid matchId, byte[]? bytes, string? token, string fieldName = "file", string fileName = "foto.jpg")
    {
        var content = new MultipartFormDataContent();
        if (bytes is not null)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            content.Add(file, fieldName, fileName);
        }

        var request = new HttpRequestMessage(HttpMethod.Post, ImagePath(matchId)) { Content = content };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    internal static HttpRequestMessage Delete(Guid matchId, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, ImagePath(matchId));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    internal static async Task<Guid> InsertMatchAsync(
        WebApplicationFactory<Program> factory,
        Guid organizerId,
        MatchStatus status = MatchStatus.Active,
        bool ended = false,
        int confirmed = 0)
    {
        var startsAt = ended ? DateTimeOffset.UtcNow.AddDays(-3) : DateTimeOffset.UtcNow.AddDays(5);
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida da imagem",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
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
            ConfirmedCount = confirmed,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        });
        await db.SaveChangesAsync();
        return match.Id;
    }

    internal static async Task<(MatchCoverImageSource Source, string? Key)> CoverOfAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var match = await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>()
            .Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        return (match.CoverImageSource, match.CoverImageKey);
    }

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    internal static async Task AssertProblemTypeAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"esperado {status}/{type}, veio {response.StatusCode}: {raw}");
        var json = JsonDocument.Parse(raw).RootElement;
        Assert.Equal($"https://fecha11.app/errors/{type}", json.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Valid_upload_becomes_the_cover_everywhere_and_the_stored_object_has_no_exif()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-ok");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var response = await client.SendAsync(Upload(matchId, Jpeg(withExifGps: true), token));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await JsonAsync(response);
            Assert.Equal("Upload", body.GetProperty("coverImageSource").GetString());
            var url = body.GetProperty("coverImageUrl").GetString()!;
            Assert.EndsWith(".jpg", url, StringComparison.Ordinal);

            var (source, key) = await CoverOfAsync(factory, matchId);
            Assert.Equal(MatchCoverImageSource.Upload, source);
            Assert.StartsWith($"matches/{matchId:N}/", key, StringComparison.Ordinal);
            Assert.EndsWith(key!, url, StringComparison.Ordinal);

            // R8 de ponta a ponta: o objeto realmente gravado não tem EXIF nem GPS.
            var stored = storage.TryGet(key!)!;
            Assert.Equal("image/jpeg", stored.ContentType);
            Assert.False(stored.Content.AsSpan().IndexOf("Exif"u8) >= 0, "objeto salvo não pode ter EXIF");
            Assert.False(stored.Content.AsSpan().IndexOf("GPSLatitude"u8) >= 0, "objeto salvo não pode ter GPS");

            // R1: a capa aparece nos detalhes e no preview.
            using var detailsRequest = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}/{matchId}");
            detailsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var details = await client.SendAsync(detailsRequest);
            var detailsJson = await JsonAsync(details);
            Assert.Equal(url, detailsJson.GetProperty("coverImageUrl").GetString());
            Assert.Equal("Upload", detailsJson.GetProperty("coverImageSource").GetString());

            using var preview = await client.GetAsync($"{MatchesPath}/{matchId}/preview");
            Assert.Equal(url, (await JsonAsync(preview)).GetProperty("coverImageUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Replacing_the_cover_deletes_the_previous_object_only_after_the_swap()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-replace");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var first = await client.SendAsync(Upload(matchId, Jpeg(), token));
            var (_, firstKey) = await CoverOfAsync(factory, matchId);
            using var second = await client.SendAsync(Upload(matchId, Jpeg(200, 100), token));
            var (_, secondKey) = await CoverOfAsync(factory, matchId);

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.NotEqual(firstKey, secondKey);
            Assert.Null(storage.TryGet(firstKey!));
            Assert.NotNull(storage.TryGet(secondKey!));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Invalid_files_are_refused_with_a_clear_code_and_never_change_the_cover()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-invalid");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();
            var before = storage.Keys.Count;

            // R9: o nome/tipo mentem; o conteúdo é texto/SVG.
            using var text = await client.SendAsync(Upload(matchId, Encoding.UTF8.GetBytes("não sou imagem"), token));
            await AssertProblemTypeAsync(text, HttpStatusCode.BadRequest, "unsupported-image-type");

            using var svg = await client.SendAsync(Upload(matchId, Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"), token, fileName: "x.png"));
            await AssertProblemTypeAsync(svg, HttpStatusCode.BadRequest, "unsupported-image-type");

            var corrupted = Jpeg();
            Array.Clear(corrupted, 40, corrupted.Length - 60);
            using var broken = await client.SendAsync(Upload(matchId, corrupted, token));
            await AssertProblemTypeAsync(broken, HttpStatusCode.BadRequest, "invalid-image");

            using var noFile = await client.SendAsync(Upload(matchId, null, token));
            await AssertProblemTypeAsync(noFile, HttpStatusCode.BadRequest, "invalid-image");

            using var wrongField = await client.SendAsync(Upload(matchId, Jpeg(), token, fieldName: "outro"));
            await AssertProblemTypeAsync(wrongField, HttpStatusCode.BadRequest, "invalid-image");

            using var json = new HttpRequestMessage(HttpMethod.Post, ImagePath(matchId))
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            json.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var notMultipart = await client.SendAsync(json);
            await AssertProblemTypeAsync(notMultipart, HttpStatusCode.BadRequest, "invalid-image");

            Assert.Equal((MatchCoverImageSource.None, (string?)null), await CoverOfAsync(factory, matchId));
            Assert.Equal(before, storage.Keys.Count);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData(5 * 1024 * 1024 + 1)]
    [InlineData(6 * 1024 * 1024)]
    public async Task Files_above_five_megabytes_are_refused_with_413_and_never_change_the_cover(int size)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-big");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var big = new byte[size];
            big[0] = 0xFF;
            big[1] = 0xD8;
            big[2] = 0xFF;

            using var response = await client.SendAsync(Upload(matchId, big, token));

            await AssertProblemTypeAsync(response, HttpStatusCode.RequestEntityTooLarge, "image-too-large");
            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(factory, matchId)).Source);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Checks_follow_the_update_match_order_401_404_403_409()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("img-org");
        var otherEmail = UniqueEmail("img-other");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var active = await InsertMatchAsync(factory, organizerId);
            var cancelled = await InsertMatchAsync(factory, organizerId, MatchStatus.Cancelled);
            var ended = await InsertMatchAsync(factory, organizerId, ended: true);

            using var anonymous = await client.SendAsync(Upload(active, Jpeg(), null));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            using var missing = await client.SendAsync(Upload(Guid.NewGuid(), Jpeg(), otherToken));
            await AssertProblemTypeAsync(missing, HttpStatusCode.NotFound, "match-not-found");

            using var forbidden = await client.SendAsync(Upload(active, Jpeg(), otherToken));
            await AssertProblemTypeAsync(forbidden, HttpStatusCode.Forbidden, "not-organizer");

            // 409 vem antes de 400: mesmo com um arquivo inválido, a partida cancelada responde 409.
            using var cancelledResponse = await client.SendAsync(Upload(cancelled, Encoding.UTF8.GetBytes("lixo"), organizerToken));
            await AssertProblemTypeAsync(cancelledResponse, HttpStatusCode.Conflict, "match-cancelled");

            using var endedResponse = await client.SendAsync(Upload(ended, Jpeg(), organizerToken));
            await AssertProblemTypeAsync(endedResponse, HttpStatusCode.Conflict, "match-ended");

            using var removeForbidden = await client.SendAsync(Delete(active, otherToken));
            await AssertProblemTypeAsync(removeForbidden, HttpStatusCode.Forbidden, "not-organizer");
            using var removeCancelled = await client.SendAsync(Delete(cancelled, organizerToken));
            await AssertProblemTypeAsync(removeCancelled, HttpStatusCode.Conflict, "match-cancelled");
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Confirmed_participants_do_not_block_changing_the_cover()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-confirmed");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId, confirmed: 4);

            using var response = await client.SendAsync(Upload(matchId, Jpeg(), token));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Storage_failure_returns_503_and_keeps_the_previous_cover()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-503");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var ok = await client.SendAsync(Upload(matchId, Jpeg(), token));
            var (_, keyBefore) = await CoverOfAsync(factory, matchId);

            storage.FailWith = "storage fora do ar";
            try
            {
                using var failed = await client.SendAsync(Upload(matchId, Jpeg(200, 100), token));
                await AssertProblemTypeAsync(failed, HttpStatusCode.ServiceUnavailable, "image-storage-unavailable");
            }
            finally
            {
                storage.FailWith = null;
            }

            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal((MatchCoverImageSource.Upload, keyBefore), await CoverOfAsync(factory, matchId));
            Assert.NotNull(storage.TryGet(keyBefore!));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Remove_goes_back_to_the_fallback_deletes_the_object_and_is_idempotent()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-remove");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var uploaded = await client.SendAsync(Upload(matchId, Jpeg(), token));
            var (_, key) = await CoverOfAsync(factory, matchId);

            using var removed = await client.SendAsync(Delete(matchId, token));
            using var removedAgain = await client.SendAsync(Delete(matchId, token));

            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, removedAgain.StatusCode);
            Assert.Equal((MatchCoverImageSource.None, (string?)null), await CoverOfAsync(factory, matchId));
            Assert.Null(storage.TryGet(key!));

            using var preview = await client.GetAsync($"{MatchesPath}/{matchId}/preview");
            Assert.Equal("/brand/match-cover-fallback.svg", (await JsonAsync(preview)).GetProperty("coverImageUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    /// <summary>Storage que, logo depois de gravar, deixa o teste mudar a capa "por outra requisição".</summary>
    private sealed class RacingStorage(FakeImageStorage inner, Func<Task> afterPut) : IImageStorage
    {
        public async Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken, TimeSpan? cacheMaxAge = null)
        {
            await inner.PutAsync(key, content, contentType, cancellationToken, cacheMaxAge);
            await afterPut();
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken) => inner.DeleteAsync(key, cancellationToken);
    }

    [Fact]
    public async Task Cover_changed_by_another_request_in_the_middle_is_a_409_and_the_new_object_is_cleaned_up()
    {
        await using var baseFactory = new MatchTestFactory();
        var fake = baseFactory.Services.GetRequiredService<FakeImageStorage>();
        Guid matchId = default;
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImageStorage>();
            services.AddSingleton<IImageStorage>(sp => new RacingStorage(fake, async () =>
            {
                // Outra requisição troca a capa entre o upload ao storage e a troca no banco.
                using var scope = sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<Match>().Where(m => m.Id == matchId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(m => m.CoverImageSource, MatchCoverImageSource.Upload)
                        .SetProperty(m => m.CoverImageKey, "matches/outra/capa.jpg"));
            }));
        }));
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-conflict");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            matchId = await InsertMatchAsync(factory, userId);

            using var response = await client.SendAsync(Upload(matchId, Jpeg(), token));

            await AssertProblemTypeAsync(response, HttpStatusCode.Conflict, "cover-conflict");
            Assert.Equal((MatchCoverImageSource.Upload, "matches/outra/capa.jpg"), await CoverOfAsync(factory, matchId));
            Assert.DoesNotContain(fake.Keys, k => k.StartsWith($"matches/{matchId:N}/", StringComparison.Ordinal));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Concurrent_uploads_leave_exactly_one_object_and_a_consistent_cover()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-race");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
            {
                using var response = await client.SendAsync(Upload(matchId, Jpeg(), token));
                return response.StatusCode;
            }));

            Assert.All(responses, status => Assert.True(
                status is HttpStatusCode.OK or HttpStatusCode.Conflict, $"status inesperado {status}"));
            Assert.Contains(HttpStatusCode.OK, responses);

            var (source, key) = await CoverOfAsync(factory, matchId);
            Assert.Equal(MatchCoverImageSource.Upload, source);
            var mine = storage.Keys.Where(k => k.StartsWith($"matches/{matchId:N}/", StringComparison.Ordinal)).ToList();
            Assert.Equal([key!], mine);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Rate_limit_returns_429_per_user_after_the_permit_limit()
    {
        await using var baseFactory = new MatchTestFactory();
        await using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:ImageUploads:PermitLimit", "2"));
        using var client = factory.CreateClient();
        var email = UniqueEmail("img-rate");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);

            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await client.SendAsync(Delete(matchId, token));
                statuses.Add(response.StatusCode);
            }

            Assert.Equal(
                [HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.TooManyRequests],
                statuses);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }
}
