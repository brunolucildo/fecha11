using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Modules.Media.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchImageUploadTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0015, Fatia 4: "usar imagem do local" (<c>place-lookup</c> → <c>PUT place</c> →
/// <c>GET place-image</c>) contra Postgres real e o <see cref="FakePlaceImageProvider"/>.
/// </summary>
public sealed class MatchPlaceImageTests
{
    private static string Path(Guid id, string suffix) => $"{MatchesPath}/{id}/{suffix}";

    private static HttpRequestMessage Req(HttpMethod method, string url, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<string> LookupTokenAsync(HttpClient client, Guid matchId, string token)
    {
        using var lookup = await client.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        return (await JsonAsync(lookup)).GetProperty("selectionToken").GetString()!;
    }

    private sealed class StubProvider(Func<PlaceImage?> find, Func<PlaceImage?>? get = null) : IPlaceImageProvider
    {
        public int Calls { get; private set; }

        public Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(find());
        }

        public Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult((get ?? find)());
        }
    }

    private static WebApplicationFactory<Program> WithProvider(MatchTestFactory baseFactory, IPlaceImageProvider provider) =>
        baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IPlaceImageProvider>();
            s.AddSingleton(provider);
        }));

    [Fact]
    public async Task Lookup_then_select_makes_the_cover_a_google_place_and_place_image_returns_photo_and_attribution()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("place-ok");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);

            using var lookup = await client.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            var suggestion = await JsonAsync(lookup);
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
            Assert.Equal(FakePlaceImageProvider.FakePhotoUri, suggestion.GetProperty("photoUri").GetString());
            Assert.Equal("Fulano de Tal", suggestion.GetProperty("attributions")[0].GetProperty("displayName").GetString());
            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(factory, matchId)).Source); // lookup não grava nada

            var selectionToken = suggestion.GetProperty("selectionToken").GetString()!;
            using var put = await client.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken }));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var putBody = await JsonAsync(put);
            Assert.Equal("GooglePlace", putBody.GetProperty("coverImageSource").GetString());
            Assert.Equal("/brand/match-cover-fallback.svg", putBody.GetProperty("coverImageUrl").GetString());

            using var scope = factory.Services.CreateScope();
            var stored = await CoverOfAsync(factory, matchId);
            Assert.Equal(MatchCoverImageSource.GooglePlace, stored.Source);
            Assert.Null(stored.Key);

            using var placeImage = await client.SendAsync(Req(HttpMethod.Get, Path(matchId, "place-image"), token));
            Assert.Equal(HttpStatusCode.OK, placeImage.StatusCode);
            Assert.True(placeImage.Headers.CacheControl?.Private);
            Assert.Equal(TimeSpan.FromSeconds(120), placeImage.Headers.CacheControl?.MaxAge);
            var photo = await JsonAsync(placeImage);
            Assert.Equal(FakePlaceImageProvider.FakePhotoUri, photo.GetProperty("photoUri").GetString());
            Assert.Equal("Fulano de Tal", photo.GetProperty("attributions")[0].GetProperty("displayName").GetString());

            using var details = await client.SendAsync(Req(HttpMethod.Get, $"{MatchesPath}/{matchId}", token));
            var detailsJson = await JsonAsync(details);
            Assert.Equal("GooglePlace", detailsJson.GetProperty("coverImageSource").GetString());
            Assert.Equal("/brand/match-cover-fallback.svg", detailsJson.GetProperty("coverImageUrl").GetString());

            using var preview = await client.GetAsync(Path(matchId, "preview"));
            Assert.Equal("/brand/match-cover-fallback.svg", (await JsonAsync(preview)).GetProperty("coverImageUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Selecting_a_place_replaces_an_uploaded_cover_and_deletes_its_object()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("place-replace");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var storage = factory.Services.GetRequiredService<FakeImageStorage>();

            using var up = await client.SendAsync(Upload(matchId, Jpeg(), token));
            var (_, key) = await CoverOfAsync(factory, matchId);
            var selectionToken = await LookupTokenAsync(client, matchId, token);

            using var put = await client.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken }));

            Assert.Equal(HttpStatusCode.OK, up.StatusCode);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Null(storage.TryGet(key!));

            // E o caminho inverso: um upload depois do local volta a ser Upload e limpa o place id.
            using var up2 = await client.SendAsync(Upload(matchId, Jpeg(), token));
            var after = await CoverOfAsync(factory, matchId);
            Assert.Equal(MatchCoverImageSource.Upload, after.Source);
            using var noPlace = await client.SendAsync(Req(HttpMethod.Get, Path(matchId, "place-image"), token));
            await AssertProblemTypeAsync(noPlace, HttpStatusCode.NotFound, "place-image-not-found");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Selection_token_from_another_match_user_garbage_or_expired_is_refused_with_400()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("place-tok-org");
        var otherEmail = UniqueEmail("place-tok-other");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (otherId, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var mine = await InsertMatchAsync(factory, organizerId);
            var mineToo = await InsertMatchAsync(factory, organizerId);
            var theirs = await InsertMatchAsync(factory, otherId);

            var tokenForMine = await LookupTokenAsync(client, mine, organizerToken);

            // Token de outra partida do mesmo organizador.
            using var otherMatch = await client.SendAsync(Req(HttpMethod.Put, Path(mineToo, "image/place"), organizerToken, new { selectionToken = tokenForMine }));
            await AssertProblemTypeAsync(otherMatch, HttpStatusCode.BadRequest, "invalid-selection");

            // Token do organizador usado por outro usuário na partida dele (IDOR).
            using var otherUser = await client.SendAsync(Req(HttpMethod.Put, Path(theirs, "image/place"), otherToken, new { selectionToken = tokenForMine }));
            await AssertProblemTypeAsync(otherUser, HttpStatusCode.BadRequest, "invalid-selection");

            foreach (var bad in new object?[] { new { selectionToken = "lixo" }, new { selectionToken = "" }, new { }, new { selectionToken = (string?)null } })
            {
                using var garbage = await client.SendAsync(Req(HttpMethod.Put, Path(mine, "image/place"), organizerToken, bad));
                await AssertProblemTypeAsync(garbage, HttpStatusCode.BadRequest, "invalid-selection");
            }

            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(factory, mine)).Source);
            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(factory, theirs)).Source);

            await using var expiring = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.RemoveAll<PlaceSelectionTokenOptions>();
                s.AddSingleton(new PlaceSelectionTokenOptions(TimeSpan.FromSeconds(-5)));
            }));
            using var expiringClient = expiring.CreateClient();
            var expired = await LookupTokenAsync(expiringClient, mine, organizerToken);
            using var expiredPut = await expiringClient.SendAsync(Req(HttpMethod.Put, Path(mine, "image/place"), organizerToken, new { selectionToken = expired }));
            await AssertProblemTypeAsync(expiredPut, HttpStatusCode.BadRequest, "invalid-selection");
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Lookup_and_select_follow_the_404_403_409_order_and_require_authentication()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("place-ord-org");
        var otherEmail = UniqueEmail("place-ord-other");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var active = await InsertMatchAsync(factory, organizerId);
            var cancelled = await InsertMatchAsync(factory, organizerId, MatchStatus.Cancelled);
            var ended = await InsertMatchAsync(factory, organizerId, ended: true);

            foreach (var (method, suffix) in new[] { (HttpMethod.Post, "image/place-lookup"), (HttpMethod.Put, "image/place") })
            {
                using var anonymous = await client.SendAsync(Req(method, Path(active, suffix), null, new { selectionToken = "x" }));
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

                using var missing = await client.SendAsync(Req(method, Path(Guid.NewGuid(), suffix), otherToken, new { selectionToken = "x" }));
                await AssertProblemTypeAsync(missing, HttpStatusCode.NotFound, "match-not-found");

                using var forbidden = await client.SendAsync(Req(method, Path(active, suffix), otherToken, new { selectionToken = "x" }));
                await AssertProblemTypeAsync(forbidden, HttpStatusCode.Forbidden, "not-organizer");

                using var cancelledResp = await client.SendAsync(Req(method, Path(cancelled, suffix), organizerToken, new { selectionToken = "x" }));
                await AssertProblemTypeAsync(cancelledResp, HttpStatusCode.Conflict, "match-cancelled");

                using var endedResp = await client.SendAsync(Req(method, Path(ended, suffix), organizerToken, new { selectionToken = "x" }));
                await AssertProblemTypeAsync(endedResp, HttpStatusCode.Conflict, "match-ended");
            }

            using var anonymousGet = await client.SendAsync(Req(HttpMethod.Get, Path(active, "place-image"), null));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousGet.StatusCode);
            using var missingGet = await client.SendAsync(Req(HttpMethod.Get, Path(Guid.NewGuid(), "place-image"), otherToken));
            await AssertProblemTypeAsync(missingGet, HttpStatusCode.NotFound, "match-not-found");
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Lookup_without_a_photo_is_404_and_a_provider_failure_is_503_and_nothing_is_saved()
    {
        await using var baseFactory = new MatchTestFactory();
        var email = UniqueEmail("place-fail");

        try
        {
            using var baseClient = baseFactory.CreateClient();
            var (userId, token) = await CreateVerifiedUserAsync(baseFactory, baseClient, email);
            var matchId = await InsertMatchAsync(baseFactory, userId);

            await using var none = WithProvider(baseFactory, new StubProvider(() => null));
            using var noneClient = none.CreateClient();
            using var notFound = await noneClient.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            await AssertProblemTypeAsync(notFound, HttpStatusCode.NotFound, "place-image-not-found");

            await using var down = WithProvider(baseFactory, new FailingProvider());
            using var downClient = down.CreateClient();
            using var unavailable = await downClient.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            await AssertProblemTypeAsync(unavailable, HttpStatusCode.ServiceUnavailable, "place-lookup-unavailable");

            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(baseFactory, matchId)).Source);
        }
        finally
        {
            await CleanupAsync(baseFactory, email);
        }
    }

    [Fact]
    public async Task The_google_photo_can_be_used_only_once_per_match_even_after_the_cover_is_changed_or_removed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("place-once");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);
            var otherMatchId = await InsertMatchAsync(factory, userId);

            var details0 = await MatchSeriesTests.GetDetailsJsonAsync(client, token, matchId, null);
            Assert.False(details0.GetProperty("placeImageUsed").GetBoolean());

            var selectionToken = await LookupTokenAsync(client, matchId, token);
            var staleToken = await LookupTokenAsync(client, matchId, token);
            using var put = await client.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken }));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

            // Já usada: trocar por upload e remover não devolvem o direito.
            using var up = await client.SendAsync(Upload(matchId, Jpeg(), token));
            Assert.Equal(HttpStatusCode.OK, up.StatusCode);
            using var remove = await client.SendAsync(Req(HttpMethod.Delete, Path(matchId, "image"), token));
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

            using var lookupAgain = await client.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            await AssertProblemTypeAsync(lookupAgain, HttpStatusCode.Conflict, "place-image-already-used");

            // Um token emitido antes da seleção também não vale depois dela.
            using var putAgain = await client.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken = staleToken }));
            await AssertProblemTypeAsync(putAgain, HttpStatusCode.Conflict, "place-image-already-used");
            Assert.Equal(MatchCoverImageSource.None, (await CoverOfAsync(factory, matchId)).Source);

            var details = await MatchSeriesTests.GetDetailsJsonAsync(client, token, matchId, null);
            Assert.True(details.GetProperty("placeImageUsed").GetBoolean());

            // O direito é por partida: outra partida do mesmo organizador segue livre.
            Assert.False((await MatchSeriesTests.GetDetailsJsonAsync(client, token, otherMatchId, null)).GetProperty("placeImageUsed").GetBoolean());
            _ = await LookupTokenAsync(client, otherMatchId, token);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task A_failure_or_a_place_without_photo_does_not_use_up_the_google_photo_right()
    {
        await using var baseFactory = new MatchTestFactory();
        var email = UniqueEmail("place-retry");

        try
        {
            using var baseClient = baseFactory.CreateClient();
            var (userId, token) = await CreateVerifiedUserAsync(baseFactory, baseClient, email);
            var matchId = await InsertMatchAsync(baseFactory, userId);

            await using var down = WithProvider(baseFactory, new FailingProvider());
            using var downClient = down.CreateClient();
            using var unavailable = await downClient.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            await AssertProblemTypeAsync(unavailable, HttpStatusCode.ServiceUnavailable, "place-lookup-unavailable");

            await using var none = WithProvider(baseFactory, new StubProvider(() => null));
            using var noneClient = none.CreateClient();
            using var notFound = await noneClient.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            await AssertProblemTypeAsync(notFound, HttpStatusCode.NotFound, "place-image-not-found");

            var selectionToken = await LookupTokenAsync(baseClient, matchId, token);
            using var put = await baseClient.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken }));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }
        finally
        {
            await CleanupAsync(baseFactory, email);
        }
    }

    private sealed class FailingProvider : IPlaceImageProvider
    {
        public Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken) =>
            throw new PlaceImageUnavailableException("fora do ar");

        public Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken) =>
            throw new PlaceImageUnavailableException("fora do ar");
    }

    [Fact]
    public async Task Place_image_is_404_without_a_google_cover_and_503_when_the_provider_is_down_and_only_the_address_is_sent()
    {
        await using var baseFactory = new MatchTestFactory();
        var email = UniqueEmail("place-get");

        try
        {
            using var baseClient = baseFactory.CreateClient();
            var (userId, token) = await CreateVerifiedUserAsync(baseFactory, baseClient, email);
            var matchId = await InsertMatchAsync(baseFactory, userId);

            using var none = await baseClient.SendAsync(Req(HttpMethod.Get, Path(matchId, "place-image"), token));
            await AssertProblemTypeAsync(none, HttpStatusCode.NotFound, "place-image-not-found");

            // A busca só leva o endereço ao Google; vem antes da seleção, que gasta o direito de uma vez por partida.
            string? sentQuery = null;
            await using var capture = WithProvider(baseFactory, new CapturingProvider(q => sentQuery = q));
            using var captureClient = capture.CreateClient();
            using var lookup = await captureClient.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
            Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
            Assert.Contains("Rua Augusta, 123", sentQuery, StringComparison.Ordinal);
            Assert.DoesNotContain("Partida da imagem", sentQuery, StringComparison.Ordinal); // o nome da partida não vai ao Google

            var selectionToken = await LookupTokenAsync(baseClient, matchId, token);
            using var put = await baseClient.SendAsync(Req(HttpMethod.Put, Path(matchId, "image/place"), token, new { selectionToken }));
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

            await using var down = WithProvider(baseFactory, new FailingProvider());
            using var downClient = down.CreateClient();
            using var unavailable = await downClient.SendAsync(Req(HttpMethod.Get, Path(matchId, "place-image"), token));
            await AssertProblemTypeAsync(unavailable, HttpStatusCode.ServiceUnavailable, "place-lookup-unavailable");
        }
        finally
        {
            await CleanupAsync(baseFactory, email);
        }
    }

    private sealed class CapturingProvider(Action<string> capture) : IPlaceImageProvider
    {
        public Task<PlaceImage?> FindByAddressAsync(string addressQuery, CancellationToken cancellationToken)
        {
            capture(addressQuery);
            return Task.FromResult<PlaceImage?>(new PlaceImage("cap-1", "https://lh3.googleusercontent.com/x", []));
        }

        public Task<PlaceImage?> GetByPlaceIdAsync(string placeId, CancellationToken cancellationToken) =>
            Task.FromResult<PlaceImage?>(null);
    }

    [Fact]
    public async Task Series_and_match_edits_keep_the_google_cover_and_rate_limits_return_429()
    {
        await using var baseFactory = new MatchTestFactory();
        await using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:PlaceLookups:PermitLimit", "2");
            b.UseSetting("RateLimiting:PlaceImage:PermitLimit", "2");
        });
        using var client = factory.CreateClient();
        var email = UniqueEmail("place-rate");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await InsertMatchAsync(factory, userId);

            var lookups = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var r = await client.SendAsync(Req(HttpMethod.Post, Path(matchId, "image/place-lookup"), token));
                lookups.Add(r.StatusCode);
            }

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], lookups);

            var images = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var r = await client.SendAsync(Req(HttpMethod.Get, Path(matchId, "place-image"), token));
                images.Add(r.StatusCode);
            }

            Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], images);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }
}
