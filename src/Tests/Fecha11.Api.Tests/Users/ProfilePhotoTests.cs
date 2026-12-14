using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Media.Infrastructure;
using Fecha11.Modules.Users.Application;
using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SkiaSharp;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchImageUploadTests;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// Spec 0034, fatia 2: <c>PUT</c>/<c>DELETE /api/v1/me/profile/photo</c> contra Postgres real e o
/// <see cref="FakeImageStorage"/> (Development): chave <c>avatars/{guid}.jpg</c> sem id de usuário,
/// 512×512 sem EXIF, compare-and-set, limpeza do objeto antigo/novo, rate limit próprio e logs
/// sem a chave do objeto.
/// </summary>
public sealed class ProfilePhotoTests
{
    private const string PhotoPath = "/api/v1/me/profile/photo";
    private const string ProfilePath = "/api/v1/me/profile";

    private static HttpRequestMessage Put(byte[]? bytes, string? token, string fieldName = "file", string fileName = "foto.jpg")
    {
        var content = new MultipartFormDataContent();
        if (bytes is not null)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            content.Add(file, fieldName, fileName);
        }

        return WithToken(new HttpRequestMessage(HttpMethod.Put, PhotoPath) { Content = content }, token);
    }

    private static HttpRequestMessage Remove(string? token) =>
        WithToken(new HttpRequestMessage(HttpMethod.Delete, PhotoPath), token);

    private static HttpRequestMessage GetProfile(string token) =>
        WithToken(new HttpRequestMessage(HttpMethod.Get, ProfilePath), token);

    private static HttpRequestMessage WithToken(HttpRequestMessage request, string? token)
    {
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static async Task<string?> PhotoKeyOfAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>()
            .Set<UserProfile>().AsNoTracking().Where(p => p.Id == userId).Select(p => p.PhotoKey).SingleAsync();
    }

    private static IEnumerable<string> AvatarKeys(FakeImageStorage storage) =>
        storage.Keys.Where(k => k.StartsWith("avatars/", StringComparison.Ordinal));

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Lines);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }

    /// <summary>Storage que, logo depois de gravar, deixa o teste mudar a foto "por outra requisição".</summary>
    private sealed class RacingStorage(FakeImageStorage inner, Func<Task> afterPut) : IImageStorage
    {
        public async Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken, TimeSpan? cacheMaxAge = null)
        {
            await inner.PutAsync(key, content, contentType, cancellationToken, cacheMaxAge);
            await afterPut();
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken) => inner.DeleteAsync(key, cancellationToken);
    }

    /// <summary>Grava no fake e então "o cliente aborta": cancela o token (e opcionalmente lança).</summary>
    private sealed class CancellingStorage(FakeImageStorage inner, CancellationTokenSource cts, bool throwAfterPut) : IImageStorage
    {
        public async Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken, TimeSpan? cacheMaxAge = null)
        {
            await inner.PutAsync(key, content, contentType, CancellationToken.None, cacheMaxAge);
            await cts.CancelAsync();
            if (throwAfterPut)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken) => inner.DeleteAsync(key, cancellationToken);
    }

    [Fact]
    public async Task Valid_upload_stores_a_512_square_without_exif_under_an_avatars_key_and_shows_in_the_profile()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-ok");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var response = await client.SendAsync(Put(Jpeg(1600, 900, withExifGps: true), token));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var url = (await JsonAsync(response)).GetProperty("photoUrl").GetString()!;

            var key = await PhotoKeyOfAsync(factory, userId);
            Assert.NotNull(key);
            Assert.Matches("^avatars/[0-9a-f]{32}\\.jpg$", key);
            Assert.EndsWith($"/{key}", url, StringComparison.Ordinal);
            Assert.DoesNotContain(userId.ToString("N"), url, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(userId.ToString("D"), url, StringComparison.OrdinalIgnoreCase);

            var stored = storage.TryGet(key)!;
            Assert.Equal("image/jpeg", stored.ContentType);
            Assert.Equal(TimeSpan.FromSeconds(3600), stored.CacheMaxAge);
            Assert.False(stored.Content.AsSpan().IndexOf("Exif"u8) >= 0, "objeto salvo não pode ter EXIF");
            Assert.False(stored.Content.AsSpan().IndexOf("GPSLatitude"u8) >= 0, "objeto salvo não pode ter GPS");
            using var bitmap = SKBitmap.Decode(stored.Content);
            Assert.Equal(512, bitmap.Width);
            Assert.Equal(512, bitmap.Height);

            using var profile = await client.SendAsync(GetProfile(token));
            Assert.Equal(url, (await JsonAsync(profile)).GetProperty("photoUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Replacing_the_photo_deletes_the_previous_object()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-replace");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var first = await client.SendAsync(Put(Jpeg(), token));
            var firstKey = await PhotoKeyOfAsync(factory, userId);
            using var second = await client.SendAsync(Put(Jpeg(200, 100), token));
            var secondKey = await PhotoKeyOfAsync(factory, userId);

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
    public async Task Invalid_files_are_refused_with_a_clear_code_and_change_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-invalid");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var text = await client.SendAsync(Put(Encoding.UTF8.GetBytes("não sou imagem"), token));
            await AssertProblemTypeAsync(text, HttpStatusCode.BadRequest, "unsupported-image-type");

            // Assinatura falsa: nome/tipo dizem imagem, o conteúdo é SVG.
            using var svg = await client.SendAsync(Put(Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"), token, fileName: "x.png"));
            await AssertProblemTypeAsync(svg, HttpStatusCode.BadRequest, "unsupported-image-type");

            // Animada (GIF) recusada pelo conteúdo.
            using var gif = await client.SendAsync(Put(Encoding.ASCII.GetBytes("GIF89a\x01\x00\x01\x00\x00\x00\x00;"), token, fileName: "x.webp"));
            await AssertProblemTypeAsync(gif, HttpStatusCode.BadRequest, "unsupported-image-type");

            var corrupted = Jpeg();
            Array.Clear(corrupted, 40, corrupted.Length - 60);
            using var broken = await client.SendAsync(Put(corrupted, token));
            await AssertProblemTypeAsync(broken, HttpStatusCode.BadRequest, "invalid-image");

            using var empty = await client.SendAsync(Put([], token));
            await AssertProblemTypeAsync(empty, HttpStatusCode.BadRequest, "invalid-image");

            using var noFile = await client.SendAsync(Put(null, token));
            await AssertProblemTypeAsync(noFile, HttpStatusCode.BadRequest, "invalid-image");

            using var wrongField = await client.SendAsync(Put(Jpeg(), token, fieldName: "outro"));
            await AssertProblemTypeAsync(wrongField, HttpStatusCode.BadRequest, "invalid-image");

            using var json = WithToken(
                new HttpRequestMessage(HttpMethod.Put, PhotoPath) { Content = new StringContent("{}", Encoding.UTF8, "application/json") },
                token);
            using var notMultipart = await client.SendAsync(json);
            await AssertProblemTypeAsync(notMultipart, HttpStatusCode.BadRequest, "invalid-image");

            Assert.Null(await PhotoKeyOfAsync(factory, userId));
            Assert.Empty(AvatarKeys(storage));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData(5 * 1024 * 1024 + 1)]
    [InlineData(6 * 1024 * 1024)]
    public async Task Files_above_five_megabytes_are_refused_with_413(int size)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-big");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var big = new byte[size];
            big[0] = 0xFF;
            big[1] = 0xD8;
            big[2] = 0xFF;

            using var response = await client.SendAsync(Put(big, token));

            await AssertProblemTypeAsync(response, HttpStatusCode.RequestEntityTooLarge, "image-too-large");
            Assert.Null(await PhotoKeyOfAsync(factory, userId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Storage_failure_returns_503_and_keeps_the_previous_photo()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-503");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var ok = await client.SendAsync(Put(Jpeg(), token));
            var keyBefore = await PhotoKeyOfAsync(factory, userId);

            storage.FailWith = "storage fora do ar";
            try
            {
                using var failed = await client.SendAsync(Put(Jpeg(200, 100), token));
                await AssertProblemTypeAsync(failed, HttpStatusCode.ServiceUnavailable, "image-storage-unavailable");
            }
            finally
            {
                storage.FailWith = null;
            }

            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal(keyBefore, await PhotoKeyOfAsync(factory, userId));
            Assert.NotNull(storage.TryGet(keyBefore!));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Photo_changed_by_another_request_in_the_middle_is_a_409_and_the_new_object_is_cleaned_up()
    {
        await using var baseFactory = new MatchTestFactory();
        var fake = baseFactory.Services.GetRequiredService<FakeImageStorage>();
        Guid userId = default;
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImageStorage>();
            services.AddSingleton<IImageStorage>(sp => new RacingStorage(fake, async () =>
            {
                using var scope = sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<UserProfile>().Where(p => p.Id == userId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoKey, "avatars/outra.jpg"));
            }));
        }));
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-conflict");

        try
        {
            (userId, var token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await client.SendAsync(Put(Jpeg(), token));

            await AssertProblemTypeAsync(response, HttpStatusCode.Conflict, "photo-conflict");
            Assert.Equal("avatars/outra.jpg", await PhotoKeyOfAsync(factory, userId));
            Assert.Empty(AvatarKeys(fake));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Concurrent_uploads_leave_exactly_one_object_and_a_consistent_photo()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-race");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
            {
                using var response = await client.SendAsync(Put(Jpeg(), token));
                return (response.StatusCode, Body: await response.Content.ReadAsStringAsync());
            }));

            Assert.All(responses, r => Assert.True(
                r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"status inesperado {r.StatusCode}"));
            Assert.All(responses.Where(r => r.StatusCode == HttpStatusCode.Conflict), r => Assert.Contains("photo-conflict", r.Body));
            Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);

            var key = await PhotoKeyOfAsync(factory, userId);
            Assert.Equal([key!], AvatarKeys(storage).ToList());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Delete_is_idempotent_and_removes_the_object()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-delete");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var withoutPhoto = await client.SendAsync(Remove(token));
            Assert.Equal(HttpStatusCode.NoContent, withoutPhoto.StatusCode);

            using var uploaded = await client.SendAsync(Put(Jpeg(), token));
            var key = await PhotoKeyOfAsync(factory, userId);
            Assert.NotNull(storage.TryGet(key!));

            using var removed = await client.SendAsync(Remove(token));
            using var removedAgain = await client.SendAsync(Remove(token));

            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, removedAgain.StatusCode);
            Assert.Null(await PhotoKeyOfAsync(factory, userId));
            Assert.Null(storage.TryGet(key!));

            using var profile = await client.SendAsync(GetProfile(token));
            Assert.Equal(System.Text.Json.JsonValueKind.Null, (await JsonAsync(profile)).GetProperty("photoUrl").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Internal_removal_operation_deletes_the_object_and_clears_the_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-internal");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();
            using var uploaded = await client.SendAsync(Put(Jpeg(), token));
            var key = await PhotoKeyOfAsync(factory, userId);

            using (var scope = factory.Services.CreateScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<RemoveProfilePhotoUseCase>()
                    .ExecuteAsync(userId, CancellationToken.None);
                Assert.Equal(ProfilePhotoOutcome.Updated, result.Outcome);
            }

            Assert.Null(await PhotoKeyOfAsync(factory, userId));
            Assert.Null(storage.TryGet(key!));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Missing_profile_is_a_404_for_both_endpoints_and_nothing_is_stored()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-noprofile");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();
            using (var scope = factory.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<Fecha11DbContext>()
                    .Set<UserProfile>().Where(p => p.Id == userId).ExecuteDeleteAsync();
            }

            using var put = await client.SendAsync(Put(Jpeg(), token));
            await AssertProblemTypeAsync(put, HttpStatusCode.NotFound, "profile-not-found");
            using var delete = await client.SendAsync(Remove(token));
            await AssertProblemTypeAsync(delete, HttpStatusCode.NotFound, "profile-not-found");
            Assert.Empty(AvatarKeys(storage));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Anonymous_gets_401_and_an_unverified_user_gets_403_without_touching_the_storage()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-unverified");

        try
        {
            var unverifiedId = await RegisterAsync(client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var anonymousPut = await client.SendAsync(Put(Jpeg(), null));
            using var anonymousDelete = await client.SendAsync(Remove(null));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousPut.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDelete.StatusCode);

            var token = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            using var put = await client.SendAsync(Put(Jpeg(), token));
            using var delete = await client.SendAsync(Remove(token));
            Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
            Assert.Empty(AvatarKeys(storage));
            Assert.Null(await PhotoKeyOfAsync(factory, unverifiedId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Rate_limit_returns_429_per_user_with_its_own_policy()
    {
        await using var baseFactory = new MatchTestFactory();
        await using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:ProfilePhotoUploads:PermitLimit", "2"));
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-rate");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var statuses = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await client.SendAsync(Remove(token));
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

    [Fact]
    public async Task No_log_line_contains_the_object_key_even_when_storage_calls_fail()
    {
        var logs = new CapturingLoggerProvider();
        await using var baseFactory = new MatchTestFactory();
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddLogging(l => l.AddProvider(logs))));
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-logs");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var first = await client.SendAsync(Put(Jpeg(), token));
            var firstKey = (await PhotoKeyOfAsync(factory, userId))!;

            // Storage fora do ar: o upload falha (503) e a limpeza do objeto antigo também não conseguiria.
            storage.FailWith = "storage fora do ar";
            try
            {
                using var failedPut = await client.SendAsync(Put(Jpeg(200, 100), token));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, failedPut.StatusCode);
                using var removed = await client.SendAsync(Remove(token));
                Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
            }
            finally
            {
                storage.FailWith = null;
            }

            Assert.NotEmpty(logs.Lines);
            var fileId = firstKey["avatars/".Length..^".jpg".Length];
            Assert.All(logs.Lines, line =>
            {
                Assert.DoesNotContain(fileId, line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("avatars/", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("foto.jpg", line, StringComparison.OrdinalIgnoreCase);
            });
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Client_abort_during_the_storage_put_deletes_the_object_that_may_have_been_written()
    {
        await using var baseFactory = new MatchTestFactory();
        var fake = baseFactory.Services.GetRequiredService<FakeImageStorage>();
        using var cts = new CancellationTokenSource();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImageStorage>();
            services.AddSingleton<IImageStorage>(new CancellingStorage(fake, cts, throwAfterPut: true));
        }));
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-abort-put");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            using var scope = factory.Services.CreateScope();
            var useCase = scope.ServiceProvider.GetRequiredService<UploadProfilePhotoUseCase>();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                useCase.ExecuteAsync(userId, _ => Task.FromResult<ReadOnlyMemory<byte>?>(Jpeg()), cts.Token));

            Assert.Empty(AvatarKeys(fake));
            Assert.Null(await PhotoKeyOfAsync(factory, userId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Client_abort_after_the_storage_put_still_completes_the_swap()
    {
        await using var baseFactory = new MatchTestFactory();
        var fake = baseFactory.Services.GetRequiredService<FakeImageStorage>();
        using var cts = new CancellationTokenSource();
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IImageStorage>();
            services.AddSingleton<IImageStorage>(new CancellingStorage(fake, cts, throwAfterPut: false));
        }));
        using var client = factory.CreateClient();
        var email = UniqueEmail("photo-abort-swap");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            using var scope = factory.Services.CreateScope();
            var useCase = scope.ServiceProvider.GetRequiredService<UploadProfilePhotoUseCase>();

            var result = await useCase.ExecuteAsync(userId, _ => Task.FromResult<ReadOnlyMemory<byte>?>(Jpeg()), cts.Token);

            Assert.True(cts.IsCancellationRequested);
            Assert.Equal(ProfilePhotoOutcome.Updated, result.Outcome);
            var key = await PhotoKeyOfAsync(factory, userId);
            Assert.NotNull(key);
            Assert.Equal([key], AvatarKeys(fake));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }
}
