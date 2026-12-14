using System.Collections.Concurrent;
using System.Net;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Media.Infrastructure;
using Fecha11.Shared.Contracts.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fecha11.Api.Tests.Media;

/// <summary>
/// Spec 0015, Fatia 2: forma das chamadas REST ao Supabase Storage e mapeamento de
/// falhas para <see cref="ImageStorageUnavailableException"/> (handler falso, sem rede).
/// </summary>
public sealed class SupabaseImageStorageTests
{
    private static readonly SupabaseStorageOptions Options =
        new("https://proj.supabase.test", "service-key-segredo", "match-covers");

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Url, string? Auth, string? ContentType, string? CacheControl, string? Upsert, int Length)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Calls.Add((
                request.Method,
                request.RequestUri,
                request.Headers.Authorization?.ToString(),
                request.Content?.Headers.ContentType?.MediaType,
                request.Headers.TryGetValues("cache-control", out var cc) ? string.Join(",", cc) : null,
                request.Headers.TryGetValues("x-upsert", out var up) ? string.Join(",", up) : null,
                body.Length));
            return respond(request);
        }
    }

    private static (SupabaseImageStorage Storage, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        return (new SupabaseImageStorage(new HttpClient(handler), Options), handler);
    }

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

    private static async Task<IReadOnlyCollection<string>> RunPutAndDeleteAsync(bool silenceClientLogs)
    {
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddSingleton(Options);
        var builder = silenceClientLogs
            ? services.AddSupabaseImageStorageClient()
            : services.AddHttpClient<IImageStorage, SupabaseImageStorage>();
        builder.ConfigurePrimaryHttpMessageHandler(() => new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        await using var provider = services.BuildServiceProvider();
        var storage = provider.GetRequiredService<IImageStorage>();
        await storage.PutAsync("avatars/0123456789abcdef0123456789abcdef.jpg", new byte[] { 1 }, "image/jpeg", CancellationToken.None);
        await storage.DeleteAsync("avatars/0123456789abcdef0123456789abcdef.jpg", CancellationToken.None);
        return logs.Lines.ToArray();
    }

    [Fact]
    public async Task Typed_client_from_di_logs_no_object_key_on_put_or_delete()
    {
        // Controle: sem o registro do projeto, o log padrão do IHttpClientFactory vaza a chave.
        var control = await RunPutAndDeleteAsync(silenceClientLogs: false);
        Assert.Contains(control, l => l.Contains("avatars/", StringComparison.Ordinal));

        var lines = await RunPutAndDeleteAsync(silenceClientLogs: true);
        Assert.All(lines, l =>
        {
            Assert.DoesNotContain("avatars/", l, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("0123456789abcdef", l, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Public_base_url_points_at_the_public_bucket_without_trailing_slash()
    {
        Assert.Equal(
            "https://proj.supabase.test/storage/v1/object/public/match-covers",
            Options.PublicBaseUrl);
    }

    [Fact]
    public async Task Put_posts_the_bytes_with_service_key_immutable_cache_and_no_upsert()
    {
        var (storage, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await storage.PutAsync("matches/abc/1.jpg", new byte[] { 1, 2, 3, 4 }, "image/jpeg", CancellationToken.None);

        var call = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("https://proj.supabase.test/storage/v1/object/match-covers/matches/abc/1.jpg", call.Url!.ToString());
        Assert.Equal("Bearer service-key-segredo", call.Auth);
        Assert.Equal("image/jpeg", call.ContentType);
        Assert.Equal("max-age=31536000", call.CacheControl);
        Assert.Equal("false", call.Upsert);
        Assert.Equal(4, call.Length);
    }

    [Fact]
    public async Task Put_with_a_custom_cache_max_age_sends_it_in_seconds()
    {
        var (storage, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));

        await storage.PutAsync("avatars/a.jpg", new byte[] { 1 }, "image/jpeg", CancellationToken.None, TimeSpan.FromSeconds(3600));

        Assert.Equal("max-age=3600", Assert.Single(handler.Calls).CacheControl);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Put_failure_status_becomes_storage_unavailable_without_leaking_the_key(HttpStatusCode status)
    {
        var (storage, _) = Create(_ => new HttpResponseMessage(status));

        var ex = await Assert.ThrowsAsync<ImageStorageUnavailableException>(() =>
            storage.PutAsync("k.jpg", new byte[] { 1 }, "image/jpeg", CancellationToken.None));

        Assert.DoesNotContain("service-key-segredo", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Network_failure_becomes_storage_unavailable()
    {
        var (storage, _) = Create(_ => throw new HttpRequestException("rede fora do ar"));

        await Assert.ThrowsAsync<ImageStorageUnavailableException>(() =>
            storage.PutAsync("k.jpg", new byte[] { 1 }, "image/jpeg", CancellationToken.None));
    }

    [Fact]
    public async Task Delete_issues_delete_and_treats_not_found_as_success()
    {
        var (storage, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await storage.DeleteAsync("matches/abc/1.jpg", CancellationToken.None);

        var call = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Delete, call.Method);
        Assert.Equal("https://proj.supabase.test/storage/v1/object/match-covers/matches/abc/1.jpg", call.Url!.ToString());
        Assert.Equal("Bearer service-key-segredo", call.Auth);
    }

    [Fact]
    public async Task Delete_server_error_becomes_storage_unavailable()
    {
        var (storage, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<ImageStorageUnavailableException>(() =>
            storage.DeleteAsync("k.jpg", CancellationToken.None));
    }

    [Fact]
    public async Task Fake_storage_round_trips_objects_and_can_simulate_failure()
    {
        var fake = new FakeImageStorage();

        await fake.PutAsync("a.jpg", new byte[] { 9, 8 }, "image/jpeg", CancellationToken.None);
        Assert.Equal(new byte[] { 9, 8 }, fake.TryGet("a.jpg")!.Content);

        await fake.DeleteAsync("a.jpg", CancellationToken.None);
        Assert.Null(fake.TryGet("a.jpg"));

        fake.FailWith = "storage fora do ar";
        await Assert.ThrowsAsync<ImageStorageUnavailableException>(() =>
            fake.PutAsync("b.jpg", new byte[] { 1 }, "image/jpeg", CancellationToken.None));
    }
}
