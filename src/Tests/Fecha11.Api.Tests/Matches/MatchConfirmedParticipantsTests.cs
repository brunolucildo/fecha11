using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ListReservationsTestSupport;
using static Fecha11.Api.Tests.Users.UserPhotoLookupTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0034 (fatia 5, R10/R11): <c>confirmedParticipants[{ photoUrl, isMe }]</c> no detalhe da partida
/// (só para logado verificado), sem nome, id nem chave do objeto; só quem tem foto ou é o próprio
/// usuário; máximo de 10; ordem sem relação com a de entrada nem com o papel de organizador. A
/// listagem pública, a autenticada e a prévia anônima seguem sem foto. Contra Postgres real.
/// </summary>
public sealed class MatchConfirmedParticipantsTests
{
    private static readonly string[] ParticipantKeys = ["isMe", "photoUrl"];

    /// <summary>Chave de objeto com prefixo hexadecimal controlado pelo teste (ordem da URL previsível).</summary>
    private static string KeyWithPrefix(char prefix) => $"avatars/{prefix}0000000-0000-4000-8000-{Guid.NewGuid().ToString("N")[..12]}.jpg";

    private static async Task<JsonDocument> GetDetailsAsync(HttpClient client, Guid matchId, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}/{matchId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static async Task InsertProfilesAsync(MatchTestFactory factory, IEnumerable<(Guid Id, string Key)> users)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        foreach (var (id, key) in users)
        {
            db.Set<UserProfile>().Add(new UserProfile { Id = id, FullName = "Fulano de Tal Secreto", PhotoKey = key });
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Logged_non_owner_sees_photos_with_isMe_only_for_self_and_no_ids_names_or_keys()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp-org");
        var meEmail = UniqueEmail("cp-me");
        var otherEmail = UniqueEmail("cp-other");
        var noPhotoEmail = UniqueEmail("cp-nophoto");
        var viewerEmail = UniqueEmail("cp-viewer");

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (meId, meToken) = await CreateVerifiedUserAsync(factory, client, meEmail);
            var (otherId, _) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (noPhotoId, _) = await CreateVerifiedUserAsync(factory, client, noPhotoEmail);
            var (_, viewerToken) = await CreateVerifiedUserAsync(factory, client, viewerEmail);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 20);
            foreach (var id in new[] { meId, otherId, noPhotoId })
            {
                await AddReservationAsync(factory, fixture.OccurrenceId, id, MatchReservationStatus.Confirmed);
            }

            var orgKey = KeyWithPrefix('a');
            var meKey = KeyWithPrefix('b');
            var otherKey = KeyWithPrefix('c');
            await SetPhotoKeyAsync(factory, orgId, orgKey);
            await SetPhotoKeyAsync(factory, meId, meKey);
            await SetPhotoKeyAsync(factory, otherId, otherKey);

            using var asMe = await GetDetailsAsync(client, fixture.MatchId, meToken);
            var list = asMe.RootElement.GetProperty("confirmedParticipants").EnumerateArray().ToList();

            // Sem foto e sem ser eu (noPhoto) não aparece; organizador, eu e outro aparecem.
            Assert.Equal(3, list.Count);
            Assert.All(list, p => Assert.Equal(ParticipantKeys, p.EnumerateObject().Select(x => x.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray()));
            Assert.Equal(1, list.Count(p => p.GetProperty("isMe").GetBoolean()));
            var mine = list.Single(p => p.GetProperty("isMe").GetBoolean());
            Assert.EndsWith("/" + meKey, mine.GetProperty("photoUrl").GetString());
            Assert.Equal(
                new[] { orgKey, meKey, otherKey }.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                list.Select(p => p.GetProperty("photoUrl").GetString()!).Select(u => u[(u.IndexOf("avatars/", StringComparison.Ordinal))..]).ToArray());

            var rawParticipants = asMe.RootElement.GetProperty("confirmedParticipants").GetRawText();
            foreach (var secret in new[] { orgId, meId, otherId, noPhotoId })
            {
                Assert.DoesNotContain(secret.ToString(), rawParticipants, StringComparison.OrdinalIgnoreCase);
            }

            Assert.DoesNotContain("Fulano", rawParticipants);
            Assert.DoesNotContain("@", rawParticipants);

            // Outro logado (sem reserva): vê as mesmas fotos, mas nenhum isMe.
            using var asViewer = await GetDetailsAsync(client, fixture.MatchId, viewerToken);
            var viewerList = asViewer.RootElement.GetProperty("confirmedParticipants").EnumerateArray().ToList();
            Assert.Equal(3, viewerList.Count);
            Assert.DoesNotContain(viewerList, p => p.GetProperty("isMe").GetBoolean());
        }
        finally
        {
            foreach (var email in new[] { orgEmail, meEmail, otherEmail, noPhotoEmail, viewerEmail })
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Viewer_without_photo_appears_as_isMe_with_null_photo_and_others_without_photo_are_omitted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp2-org");
        var meEmail = UniqueEmail("cp2-me");

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (meId, meToken) = await CreateVerifiedUserAsync(factory, client, meEmail);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 10);
            await AddReservationAsync(factory, fixture.OccurrenceId, meId, MatchReservationStatus.Confirmed);

            using var details = await GetDetailsAsync(client, fixture.MatchId, meToken);
            var only = Assert.Single(details.RootElement.GetProperty("confirmedParticipants").EnumerateArray());
            Assert.True(only.GetProperty("isMe").GetBoolean());
            Assert.Equal(JsonValueKind.Null, only.GetProperty("photoUrl").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, orgEmail);
            await CleanupAsync(factory, meEmail);
        }
    }

    [Fact]
    public async Task Pending_and_waitlisted_users_with_photo_do_not_appear_and_no_confirmed_yields_an_empty_list()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp3-org");
        var pendEmail = UniqueEmail("cp3-pend");
        var viewerEmail = UniqueEmail("cp3-view");

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (pendId, _) = await CreateVerifiedUserAsync(factory, client, pendEmail);
            var (_, viewerToken) = await CreateVerifiedUserAsync(factory, client, viewerEmail);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 10);
            await AddReservationAsync(factory, fixture.OccurrenceId, pendId, MatchReservationStatus.Pending);
            await SetPhotoKeyAsync(factory, pendId, KeyWithPrefix('d'));

            using var details = await GetDetailsAsync(client, fixture.MatchId, viewerToken);

            // O organizador é confirmado mas sem foto; o pendente tem foto mas não é confirmado.
            Assert.Equal(0, details.RootElement.GetProperty("confirmedParticipants").GetArrayLength());
        }
        finally
        {
            foreach (var email in new[] { orgEmail, pendEmail, viewerEmail })
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task More_than_ten_confirmed_with_photo_returns_ten_and_keeps_the_viewer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp4-org");
        var meEmail = UniqueEmail("cp4-me");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (meId, meToken) = await CreateVerifiedUserAsync(factory, client, meEmail);
            bare = await InsertBareUsersAsync(factory, "cp4b", 12);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 40);

            // Os 12 têm chaves que ordenam antes da do espectador, para provar que o corte não o expulsa.
            await InsertProfilesAsync(factory, bare.Select((u, i) => (u.Id, KeyWithPrefix((char)('1' + (i % 9))))));
            await SetPhotoKeyAsync(factory, meId, KeyWithPrefix('f'));
            foreach (var (id, _) in bare)
            {
                await AddReservationAsync(factory, fixture.OccurrenceId, id, MatchReservationStatus.Confirmed);
            }

            await AddReservationAsync(factory, fixture.OccurrenceId, meId, MatchReservationStatus.Confirmed);

            using var details = await GetDetailsAsync(client, fixture.MatchId, meToken);
            var list = details.RootElement.GetProperty("confirmedParticipants").EnumerateArray().ToList();

            Assert.Equal(10, list.Count);
            Assert.Equal(1, list.Count(p => p.GetProperty("isMe").GetBoolean()));
            var urls = list.Select(p => p.GetProperty("photoUrl").GetString()!).ToList();
            Assert.Equal(urls.OrderBy(u => u, StringComparer.Ordinal).ToList(), urls);
        }
        finally
        {
            await CleanupAsync(factory, orgEmail);
            await CleanupAsync(factory, meEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    /// <summary>
    /// Determinístico: as chaves são fixadas pelo teste. Entrada: organizador (fixture), depois f, e, d, b, a, 9;
    /// o organizador recebe a chave 'c'. A ordem devolvida deve ser a da chave (9, a, b, c=organizador, d, e, f):
    /// não é a ordem de entrada (inversa para os participantes) e o organizador não vem nem primeiro nem último.
    /// </summary>
    [Fact]
    public async Task Order_follows_the_photo_key_not_the_entry_order_nor_the_organizer_role()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp5-org");
        var viewerEmail = UniqueEmail("cp5-view");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (_, viewerToken) = await CreateVerifiedUserAsync(factory, client, viewerEmail);
            bare = await InsertBareUsersAsync(factory, "cp5b", 6);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 20);

            var prefixes = new[] { 'f', 'e', 'd', 'b', 'a', '9' };
            var keys = prefixes.Select(KeyWithPrefix).ToList();
            await InsertProfilesAsync(factory, bare.Select((u, i) => (u.Id, keys[i])));
            var orgKey = KeyWithPrefix('c');
            await SetPhotoKeyAsync(factory, orgId, orgKey);
            for (var i = 0; i < bare.Count; i++)
            {
                await AddReservationAsync(factory, fixture.OccurrenceId, bare[i].Id, MatchReservationStatus.Confirmed);
                await Task.Delay(15);
            }

            using var details = await GetDetailsAsync(client, fixture.MatchId, viewerToken);
            var urls = details.RootElement.GetProperty("confirmedParticipants").EnumerateArray()
                .Select(p => p.GetProperty("photoUrl").GetString()!)
                .Select(u => u[u.IndexOf("avatars/", StringComparison.Ordinal)..])
                .ToList();

            var expected = keys.Append(orgKey).OrderBy(k => k, StringComparer.Ordinal).ToList();
            Assert.Equal(expected, urls);
            Assert.NotEqual(keys.Prepend(orgKey).ToList(), urls); // não é a ordem de entrada
            Assert.NotEqual(orgKey, urls[0]);
            Assert.NotEqual(orgKey, urls[^1]);
        }
        finally
        {
            await CleanupAsync(factory, orgEmail);
            await CleanupAsync(factory, viewerEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    [Fact]
    public async Task Listings_and_anonymous_preview_never_carry_photo_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("cp6-org");
        var viewerEmail = UniqueEmail("cp6-view");

        try
        {
            var (orgId, _) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (_, viewerToken) = await CreateVerifiedUserAsync(factory, client, viewerEmail);
            var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(900 + Random.Shared.Next(0, 3000));
            var startsAt = new DateTimeOffset(day.ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: startsAt);
            var orgKey = KeyWithPrefix('a');
            await SetPhotoKeyAsync(factory, orgId, orgKey);
            var iso = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

            var anonymous = await client.GetStringAsync($"{MatchesPath}?startsOnDate={iso}&pageSize=50");
            var authRequest = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}?startsOnDate={iso}&pageSize=50");
            authRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
            using var authResponse = await client.SendAsync(authRequest);
            var authenticated = await authResponse.Content.ReadAsStringAsync();
            var preview = await client.GetStringAsync($"{MatchesPath}/{fixture.MatchId}/preview");

            foreach (var raw in new[] { anonymous, authenticated, preview })
            {
                Assert.DoesNotContain("avatars/", raw);
                Assert.DoesNotContain(orgKey, raw);
                Assert.DoesNotContain("photo", raw, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("confirmedParticipants", raw);
            }

            Assert.Contains(fixture.MatchId.ToString(), anonymous);
            Assert.Contains(fixture.MatchId.ToString(), authenticated);
        }
        finally
        {
            await CleanupAsync(factory, orgEmail);
            await CleanupAsync(factory, viewerEmail);
        }
    }
}
