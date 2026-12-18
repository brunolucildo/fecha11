using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0038, fatia 3 (R9): o <c>shareCode</c> aparece só em respostas autenticadas
/// (<c>GET /matches/{id}</c> e "Organizadas" em <c>/me/matches</c>) e nunca na listagem anônima e
/// autenticada, no preview anônimo, em <c>/me/reservations</c> nem na rota pública
/// <c>share/{code}</c>. Contra Postgres real.
///
/// Os itens são localizados por <c>id</c>/<c>occurrenceId</c> (o banco local tem centenas de
/// partidas antigas): a listagem geral é percorrida página a página até <c>hasNextPage = false</c>.
/// </summary>
public sealed class MatchShareCodeExposureTests
{
    private const string MyMatchesPath = "/api/v1/me/matches";
    private const string MyReservationsPath = "/api/v1/me/reservations";
    private const string SharePath = "/api/v1/matches/share/";
    private const string ShareCodePropertyToken = "\"shareCode\"";
    private const int MaxListingPages = 500;

    private sealed record Fixture(
        Guid MatchId,
        Guid OccurrenceId,
        string ShareCode,
        Guid OrganizerId,
        string OrganizerToken,
        string OrganizerEmail,
        Guid PlayerId,
        string PlayerToken,
        string PlayerEmail);

    // ---------------------------------------------------------------------
    // 1. Detalhes: organizador e outro usuário verificado veem o código persistido.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Details_return_valid_share_code_equal_to_persisted_for_organizer_and_non_organizer()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "details");

        try
        {
            var persisted = await ReadShareCodeAsync(factory, fixture.MatchId);
            Assert.True(ShareCodeGenerator.IsValidFormat(persisted));
            Assert.Equal(fixture.ShareCode, persisted);

            using (var organizerView = await SendGetAsync(client, $"{MatchesPath}/{fixture.MatchId}", fixture.OrganizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, organizerView.StatusCode);
                var body = await organizerView.Content.ReadAsStringAsync();
                using var json = JsonDocument.Parse(body);
                var shareCode = json.RootElement.GetProperty("shareCode").GetString();
                Assert.True(ShareCodeGenerator.IsValidFormat(shareCode), $"shareCode inválido no detalhe do organizador: {shareCode}");
                Assert.Equal(persisted, shareCode);
            }

            using (var playerView = await SendGetAsync(client, $"{MatchesPath}/{fixture.MatchId}", fixture.PlayerToken))
            {
                Assert.Equal(HttpStatusCode.OK, playerView.StatusCode);
                using var json = await JsonAsync(playerView);
                var shareCode = json.RootElement.GetProperty("shareCode").GetString();
                Assert.True(ShareCodeGenerator.IsValidFormat(shareCode), $"shareCode inválido no detalhe de não-organizador: {shareCode}");
                Assert.Equal(persisted, shareCode);
            }
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 2. /me/matches seção organizadas: o item da partida traz o código persistido.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task My_matches_organized_item_carries_share_code_equal_to_persisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "organized");

        try
        {
            var persisted = await ReadShareCodeAsync(factory, fixture.MatchId);

            var items = await FindOrganizedItemsAsync(client, fixture.OrganizerToken, fixture.OccurrenceId);
            Assert.Single(items);

            var item = items[0];
            Assert.True(item.TryGetProperty("shareCode", out var shareProperty), "Item de Organizadas sem a chave shareCode.");
            var shareCode = shareProperty.GetString();
            Assert.True(ShareCodeGenerator.IsValidFormat(shareCode), $"shareCode inválido em Organizadas: {shareCode}");
            Assert.Equal(persisted, shareCode);
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 3a. Listagem anônima: a partida aparece, nenhum item tem a chave shareCode.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_listing_contains_the_match_but_no_item_has_share_code_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "anon-list");

        try
        {
            var scan = await ScanListingAsync(client, token: null, fixture.OccurrenceId);

            Assert.True(scan.Found, "Partida do teste não apareceu na listagem anônima (varredura completa).");
            Assert.Equal(0, scan.ItemsWithShareCodeKey);
            Assert.False(scan.RawContainsShareCode, "Corpo bruto da listagem anônima contém \"shareCode\".");
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 3b. Listagem autenticada: mesma garantia com token de um usuário verificado.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Authenticated_listing_contains_the_match_but_no_item_has_share_code_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "auth-list");

        try
        {
            var scan = await ScanListingAsync(client, fixture.PlayerToken, fixture.OccurrenceId);

            Assert.True(scan.Found, "Partida do teste não apareceu na listagem autenticada (varredura completa).");
            Assert.Equal(0, scan.ItemsWithShareCodeKey);
            Assert.False(scan.RawContainsShareCode, "Corpo bruto da listagem autenticada contém \"shareCode\".");
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 3c. Preview anônimo: resposta sem a chave shareCode.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Anonymous_preview_has_no_share_code_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "preview");

        try
        {
            using var response = await SendGetAsync(client, $"{MatchesPath}/{fixture.MatchId}/preview", token: null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(ShareCodePropertyToken, body);
            using var json = JsonDocument.Parse(body);
            Assert.False(json.RootElement.TryGetProperty("shareCode", out _), "Preview anônimo com a chave shareCode.");
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 3d. /me/reservations: reserva pendente do segundo usuário na partida do primeiro.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task My_reservations_item_has_no_share_code_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "reservations");

        try
        {
            var now = DateTimeOffset.UtcNow;
            var reservationId = await ListReservationsTestSupport.InsertReservationAsync(
                factory,
                fixture.OccurrenceId,
                fixture.PlayerId,
                MatchReservationStatus.Pending,
                now,
                now);

            using var response = await SendGetAsync(client, $"{MyReservationsPath}?section=Pending&pageSize=50", fixture.PlayerToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(ShareCodePropertyToken, body);

            using var json = JsonDocument.Parse(body);
            var found = json.RootElement.GetProperty("items").EnumerateArray()
                .Where(item => item.GetProperty("reservationId").GetGuid() == reservationId)
                .ToList();

            Assert.Single(found);
            Assert.False(found[0].TryGetProperty("shareCode", out _), "Item de /me/reservations com a chave shareCode.");
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // 3e. Rota pública share/{code}: resposta sem a chave shareCode.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Public_share_response_has_no_share_code_key()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var fixture = await CreateFixtureAsync(factory, client, "share-public");

        try
        {
            using var response = await SendGetAsync(client, SharePath + fixture.ShareCode, token: null);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(ShareCodePropertyToken, body);
            using var json = JsonDocument.Parse(body);
            Assert.False(json.RootElement.TryGetProperty("shareCode", out _), "Resposta pública com a chave shareCode.");
        }
        finally
        {
            await CleanupFixtureAsync(factory, fixture);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------

    /// <summary>Organizador cria uma partida (POST real) e um segundo usuário verificado é o jogador.</summary>
    private static async Task<Fixture> CreateFixtureAsync(MatchTestFactory factory, HttpClient client, string tag)
    {
        var organizerEmail = UniqueEmail($"share-exp-{tag}-org");
        var playerEmail = UniqueEmail($"share-exp-{tag}-p");
        var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
        var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);

        var body = ValidBody();
        body["minAge"] = null;
        body["maxAge"] = null;

        using var response = await PostMatchAsync(client, body, organizerToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = await JsonAsync(response);
        var matchId = json.RootElement.GetProperty("id").GetGuid();
        var shareCode = json.RootElement.GetProperty("shareCode").GetString()!;
        var occurrenceId = await OccurrenceOfMatchAsync(factory, matchId);

        return new Fixture(matchId, occurrenceId, shareCode, organizerId, organizerToken, organizerEmail, playerId, playerToken, playerEmail);
    }

    private static async Task CleanupFixtureAsync(MatchTestFactory factory, Fixture fixture)
    {
        await CleanupAsync(factory, fixture.OrganizerEmail);
        await CleanupAsync(factory, fixture.PlayerEmail);
    }

    private static async Task<string> ReadShareCodeAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.ShareCode).SingleAsync();
    }

    private static async Task<Guid> OccurrenceOfMatchAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.MatchId == matchId)
            .Select(occurrence => occurrence.Id)
            .SingleAsync();
    }

    private static Task<HttpResponseMessage> SendGetAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    /// <summary>Itens de "Organizadas" (seção <c>Active</c>) da ocorrência, clonados para uso fora do documento.</summary>
    private static async Task<List<JsonElement>> FindOrganizedItemsAsync(HttpClient client, string token, Guid occurrenceId)
    {
        using var response = await SendGetAsync(client, $"{MyMatchesPath}?section=Active&page=1&pageSize=50", token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = await JsonAsync(response);
        return json.RootElement.GetProperty("items").EnumerateArray()
            .Where(item => item.GetProperty("occurrenceId").GetGuid() == occurrenceId)
            .Select(item => item.Clone())
            .ToList();
    }

    private sealed record ListingScan(bool Found, int ItemsScanned, int ItemsWithShareCodeKey, bool RawContainsShareCode);

    /// <summary>Percorre a listagem inteira (pageSize 50) e verifica a ausência de <c>shareCode</c> em todos os itens.</summary>
    private static async Task<ListingScan> ScanListingAsync(HttpClient client, string? token, Guid occurrenceId)
    {
        var found = false;
        var scanned = 0;
        var withKey = 0;
        var rawHasShareCode = false;

        for (var page = 1; ; page++)
        {
            Assert.True(page <= MaxListingPages, "Paginação da listagem não terminou.");

            using var response = await SendGetAsync(client, $"{MatchesPath}?page={page}&pageSize=50", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadAsStringAsync();
            rawHasShareCode |= body.Contains(ShareCodePropertyToken, StringComparison.Ordinal);

            using var json = JsonDocument.Parse(body);
            foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
            {
                scanned++;
                if (item.TryGetProperty("shareCode", out _))
                {
                    withKey++;
                }

                if (item.GetProperty("occurrenceId").GetGuid() == occurrenceId)
                {
                    found = true;
                }
            }

            if (!json.RootElement.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }
        }

        return new ListingScan(found, scanned, withKey, rawHasShareCode);
    }
}
