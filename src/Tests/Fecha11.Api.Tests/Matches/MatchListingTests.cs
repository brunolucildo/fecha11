using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1 da spec 0007 (`.plans/0007-match-listing-plan.md`): listagem de
/// partidas (<c>GET /api/v1/matches</c>) contra Postgres real. Cobre R1–R5.
///
/// Fixtures futuras e passadas, canceladas e ativas são inseridas direto via
/// <see cref="Fecha11DbContext"/>: <c>POST /api/v1/matches</c> rejeita data
/// passada, então não há outro jeito de criar uma ocorrência no passado.
/// Como a listagem é global (sem filtro por organizador), as asserções
/// olham só para as ocorrências criadas pelo próprio teste (por
/// <c>OccurrenceId</c>), e cada teste limpa as suas via
/// <see cref="CleanupAsync"/>. Os testes da coleção rodam em sequência
/// (<c>parallelizeTestCollections: false</c>), então não há escrita
/// concorrente de outro teste.
/// </summary>
public sealed class MatchListingTests
{
    // Início do dia UTC, 30 dias à frente: horários redondos e sem perda de
    // precisão no round-trip pelo Postgres (timestamptz guarda microssegundos).
    private static readonly DateTimeOffset Anchor = new(DateTime.UtcNow.Date.AddDays(30), TimeSpan.Zero);

    private static readonly string[] ExpectedItemFields =
    [
        "matchId", "occurrenceId", "name", "sportCategoryId", "competitionLevelId",
        "startsAt", "endsAt", "isFree", "pricePerParticipant", "totalCapacity",
        "availableSlots", "coverImageUrl",
    ];

    // ---------------------------------------------------------------------
    // R1 — ocorrência passada não aparece.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Past_occurrence_is_not_listed_but_future_one_is()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-past");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var (_, pastOccurrenceId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(-60));
            var (_, futureOccurrenceId) = await InsertFixtureAsync(factory, userId, Anchor);

            var (items, _) = await ReadAllAsync(client, token);

            Assert.DoesNotContain(items, item => item.OccurrenceId == pastOccurrenceId);
            Assert.Contains(items, item => item.OccurrenceId == futureOccurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R1 — partida cancelada, e ocorrência cancelada com partida ativa,
    // não aparecem; a ativa/ativa continua aparecendo.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Cancelled_match_and_cancelled_occurrence_are_not_listed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-cancel");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var (_, cancelledMatchOccurrenceId) = await InsertFixtureAsync(
                factory, userId, Anchor.AddDays(1),
                matchStatus: MatchStatus.Cancelled,
                occurrenceStatus: MatchOccurrenceStatus.Active);

            var (_, cancelledOccurrenceId) = await InsertFixtureAsync(
                factory, userId, Anchor.AddDays(2),
                matchStatus: MatchStatus.Active,
                occurrenceStatus: MatchOccurrenceStatus.Cancelled);

            var (_, visibleOccurrenceId) = await InsertFixtureAsync(
                factory, userId, Anchor.AddDays(3),
                matchStatus: MatchStatus.Active,
                occurrenceStatus: MatchOccurrenceStatus.Active);

            var (items, _) = await ReadAllAsync(client, token);

            Assert.DoesNotContain(items, item => item.OccurrenceId == cancelledMatchOccurrenceId);
            Assert.DoesNotContain(items, item => item.OccurrenceId == cancelledOccurrenceId);
            Assert.Contains(items, item => item.OccurrenceId == visibleOccurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R3 — ordenação por StartsAt crescente, inserindo fora de ordem.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Occurrences_are_ordered_by_startsAt_ascending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-order");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            // Inseridas fora de ordem de propósito.
            var (_, thirdId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(3));
            var (_, firstId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(1));
            var (_, secondId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(2));

            var (items, _) = await ReadAllAsync(client, token);

            var ours = items.Where(item => item.OccurrenceId == firstId || item.OccurrenceId == secondId || item.OccurrenceId == thirdId)
                .Select(item => item.OccurrenceId)
                .ToList();
            Assert.Equal(new[] { firstId, secondId, thirdId }, ours);

            // A lista inteira também tem que estar ordenada por StartsAt.
            AssertSortedByStartsAt(items);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R3 — desempate por OccurrenceId ascendente quando StartsAt é igual.
    // Ordem esperada comparando o GUID como hex minúsculo ("N") em ordem
    // ordinal, que coincide com a ordem bytewise do tipo uuid do Postgres.
    // Testa também a estabilidade entre páginas de tamanho 1, que é onde
    // um desempate ausente faria a ocorrência repetir ou pular.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Same_startsAt_is_broken_by_occurrenceId_ascending_and_stable_across_pages()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-tie");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var sameStart = Anchor.AddDays(5);
            var idA = Guid.NewGuid();
            var idB = Guid.NewGuid();

            // O que deveria vir por último é inserido primeiro.
            var (lowId, highId) = string.CompareOrdinal(idA.ToString("N"), idB.ToString("N")) < 0
                ? (idA, idB)
                : (idB, idA);

            await InsertFixtureAsync(factory, userId, sameStart, occurrenceId: highId);
            await InsertFixtureAsync(factory, userId, sameStart, occurrenceId: lowId);

            var (first, _) = await ReadAllAsync(client, token);
            var (second, _) = await ReadAllAsync(client, token);
            var (third, _) = await ReadAllAsync(client, token);

            // Determinístico: três leituras completas idênticas.
            Assert.Equal(first.Select(i => i.OccurrenceId), second.Select(i => i.OccurrenceId));
            Assert.Equal(first.Select(i => i.OccurrenceId), third.Select(i => i.OccurrenceId));

            var lowIndex = first.FindIndex(item => item.OccurrenceId == lowId);
            var highIndex = first.FindIndex(item => item.OccurrenceId == highId);
            Assert.True(lowIndex >= 0 && highIndex >= 0, "As duas ocorrências com o mesmo StartsAt devem aparecer na listagem.");
            Assert.True(lowIndex < highIndex, "Com StartsAt igual, OccurrenceId menor deve vir primeiro.");

            // Estabilidade sob paginação de tamanho 1: a posição do par na
            // lista completa tem que coincidir com as páginas individuais.
            using (var pageLow = await GetListAsync(client, token, $"?page={lowIndex + 1}&pageSize=1"))
            using (var pageHigh = await GetListAsync(client, token, $"?page={highIndex + 1}&pageSize=1"))
            {
                Assert.Equal(HttpStatusCode.OK, pageLow.StatusCode);
                Assert.Equal(HttpStatusCode.OK, pageHigh.StatusCode);

                using var lowJson = JsonDocument.Parse(await pageLow.Content.ReadAsStringAsync());
                using var highJson = JsonDocument.Parse(await pageHigh.Content.ReadAsStringAsync());

                Assert.Equal(lowId, lowJson.RootElement.GetProperty("items")[0].GetProperty("occurrenceId").GetGuid());
                Assert.Equal(highId, highJson.RootElement.GetProperty("items")[0].GetProperty("occurrenceId").GetGuid());
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — pagina sem repetir nem pular: varrer tudo com pageSize=2 deve
    // dar exatamente o mesmo conjunto que a varredura com pageSize grande.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Walking_pages_of_size_two_yields_every_occurrence_exactly_once()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-walk");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var ours = new List<Guid>();
            for (var i = 0; i < 5; i++)
            {
                var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(i + 1));
                ours.Add(occurrenceId);
            }

            var (bySmallPages, totalSmall) = await ReadAllAsync(client, token, pageSize: 2);
            var (byBigPages, totalBig) = await ReadAllAsync(client, token, pageSize: 50);

            Assert.Equal(totalBig, totalSmall);
            Assert.Equal(byBigPages.Select(i => i.OccurrenceId), bySmallPages.Select(i => i.OccurrenceId));
            Assert.Equal(bySmallPages.Count, totalSmall);

            foreach (var occurrenceId in ours)
            {
                Assert.Single(bySmallPages, item => item.OccurrenceId == occurrenceId);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — totalCount é do conjunto filtrado inteiro, não da página;
    // hasNextPage true na primeira página e false na última.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task First_page_reports_whole_set_totalCount_and_hasNextPage_then_last_page_has_none()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-pages");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            for (var i = 0; i < 5; i++)
            {
                await InsertFixtureAsync(factory, userId, Anchor.AddDays(i + 1));
            }

            var (all, totalCount) = await ReadAllAsync(client, token, pageSize: 50);
            Assert.True(totalCount >= 5, "Tem que contar pelo menos as 5 ocorrências do teste.");

            using (var firstPage = await GetListAsync(client, token, "?page=1&pageSize=2"))
            {
                Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
                using var json = JsonDocument.Parse(await firstPage.Content.ReadAsStringAsync());
                var root = json.RootElement;

                Assert.Equal(1, root.GetProperty("page").GetInt32());
                Assert.Equal(2, root.GetProperty("pageSize").GetInt32());
                Assert.Equal(2, root.GetProperty("items").GetArrayLength());
                Assert.Equal(totalCount, root.GetProperty("totalCount").GetInt32());
                Assert.True(root.GetProperty("hasNextPage").GetBoolean());
            }

            var lastPage = (int)Math.Ceiling(totalCount / 2.0);
            var expectedOnLastPage = totalCount - 2 * (lastPage - 1);

            using (var lastResponse = await GetListAsync(client, token, $"?page={lastPage}&pageSize=2"))
            {
                Assert.Equal(HttpStatusCode.OK, lastResponse.StatusCode);
                using var json = JsonDocument.Parse(await lastResponse.Content.ReadAsStringAsync());
                var root = json.RootElement;

                Assert.Equal(expectedOnLastPage, root.GetProperty("items").GetArrayLength());
                Assert.False(root.GetProperty("hasNextPage").GetBoolean());
                Assert.Equal(totalCount, root.GetProperty("totalCount").GetInt32());
            }

            Assert.Equal(all.Count, totalCount);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — page/pageSize fora da faixa são normalizados, nunca 400.
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("page=0", 1, 20)]
    [InlineData("page=-1", 1, 20)]
    [InlineData("pageSize=0", 1, 20)]
    [InlineData("pageSize=-3", 1, 20)]
    [InlineData("pageSize=9999", 1, 50)]
    [InlineData("page=0&pageSize=0", 1, 20)]
    public async Task Out_of_range_page_and_pageSize_are_normalized_and_never_400(string query, int expectedPage, int expectedPageSize)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-norm");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await GetListAsync(client, token, "?" + query);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(expectedPage, json.RootElement.GetProperty("page").GetInt32());
            Assert.Equal(expectedPageSize, json.RootElement.GetProperty("pageSize").GetInt32());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — valor não numérico também deve ser normalizado, nunca 400
    // (texto do critério: "não numérico ... são normalizados"). Hoje o
    // model binding do [ApiController] responde 400 antes do caso de uso.
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("page=abc")]
    [InlineData("pageSize=abc")]
    public async Task Non_numeric_page_or_pageSize_is_normalized_and_never_400(string query)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-nan");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await GetListAsync(client, token, "?" + query);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R5 — nenhuma ocorrência futura/ativa: 200, items vazio, totalCount 0.
    // A listagem é global, então para garantir o estado vazio as ocorrências
    // futuras/ativas que já existirem no banco são marcadas como Cancelled
    // só durante este teste e restauradas como Active no finally.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task No_future_active_occurrences_returns_200_with_empty_items_and_zero_total()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-empty");

        List<Guid> suppressed;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var now = DateTimeOffset.UtcNow;
            suppressed = await db.Set<MatchOccurrence>()
                .Where(o => o.StartsAt > now && o.Status == MatchOccurrenceStatus.Active)
                .Select(o => o.Id)
                .ToListAsync();
            await SetOccurrenceStatusAsync(db, suppressed, MatchOccurrenceStatus.Cancelled);
        }

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await GetListAsync(client, token, "");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.Equal(0, root.GetProperty("items").GetArrayLength());
            Assert.Equal(0, root.GetProperty("totalCount").GetInt32());
            Assert.False(root.GetProperty("hasNextPage").GetBoolean());
        }
        finally
        {
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await SetOccurrenceStatusAsync(db, suppressed, MatchOccurrenceStatus.Active);
            }

            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — forma do card: todos os campos, valores corretos, coverImageUrl
    // igual à constante de fallback, availableSlots igual a totalCapacity.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Item_has_all_card_fields_with_expected_values()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-shape");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var startsAt = Anchor.AddDays(7).AddHours(20);
            var endsAt = startsAt.AddHours(2);
            var (matchId, occurrenceId) = await InsertFixtureAsync(
                factory, userId, startsAt,
                isFree: false,
                price: 25.50m,
                totalCapacity: 12,
                name: "Pelada do Sábado",
                sport: "Society",
                level: "Rachao");

            using var response = await GetListAsync(client, token, "?page=1&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var item = json.RootElement.GetProperty("items")
                .EnumerateArray()
                .Single(element => element.GetProperty("occurrenceId").GetGuid() == occurrenceId);

            foreach (var field in ExpectedItemFields)
            {
                Assert.True(item.TryGetProperty(field, out _), $"Campo '{field}' ausente no item da listagem.");
            }

            Assert.Equal(matchId, item.GetProperty("matchId").GetGuid());
            Assert.Equal("Pelada do Sábado", item.GetProperty("name").GetString());
            Assert.Equal("Society", item.GetProperty("sportCategoryId").GetString());
            Assert.Equal("Rachao", item.GetProperty("competitionLevelId").GetString());
            Assert.Equal(startsAt, item.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(endsAt, item.GetProperty("endsAt").GetDateTimeOffset());
            Assert.False(item.GetProperty("isFree").GetBoolean());
            Assert.Equal(25.50m, item.GetProperty("pricePerParticipant").GetDecimal());
            Assert.Equal(12, item.GetProperty("totalCapacity").GetInt32());
            Assert.Equal(12, item.GetProperty("availableSlots").GetInt32()); // fixture sem reservas: vagas reais = TotalCapacity - ConfirmedCount = 12 - 0
            Assert.Equal(MatchCoverImage.FallbackUrl, item.GetProperty("coverImageUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — partida gratuita devolve pricePerParticipant null.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Free_match_card_has_null_pricePerParticipant()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("list-free");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var (_, occurrenceId) = await InsertFixtureAsync(factory, userId, Anchor.AddDays(2), isFree: true, price: null);

            using var response = await GetListAsync(client, token, "?page=1&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var item = json.RootElement.GetProperty("items")
                .EnumerateArray()
                .Single(element => element.GetProperty("occurrenceId").GetGuid() == occurrenceId);

            Assert.True(item.GetProperty("isFree").GetBoolean());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("pricePerParticipant").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private sealed record ListedOccurrence(Guid OccurrenceId, DateTimeOffset StartsAt);

    /// <summary>
    /// Chamada autenticada a <c>GET /api/v1/matches</c> com a query dada
    /// (ex.: <c>"?page=2&amp;pageSize=5"</c>, ou <c>""</c> para o default).
    /// </summary>
    private static async Task<HttpResponseMessage> GetListAsync(HttpClient client, string token, string query)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, MatchesPath + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Percorre todas as páginas com o tamanho dado, conferindo em cada uma
    /// <c>page</c>/<c>pageSize</c> ecoados, <c>totalCount</c> estável e
    /// <c>hasNextPage</c> coerente com <c>page*pageSize &lt; totalCount</c>.
    /// Devolve a lista concatenada e o <c>totalCount</c>.
    /// </summary>
    private static async Task<(List<ListedOccurrence> Items, int TotalCount)> ReadAllAsync(
        HttpClient client,
        string token,
        int pageSize = 50)
    {
        var all = new List<ListedOccurrence>();
        int? totalCount = null;
        var page = 1;

        while (true)
        {
            using var response = await GetListAsync(client, token, $"?page={page}&pageSize={pageSize}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            var total = root.GetProperty("totalCount").GetInt32();
            var hasNext = root.GetProperty("hasNextPage").GetBoolean();

            if (totalCount is null)
            {
                totalCount = total;
            }
            else
            {
                Assert.Equal(totalCount.Value, total);
            }

            Assert.Equal(page, root.GetProperty("page").GetInt32());
            Assert.Equal(pageSize, root.GetProperty("pageSize").GetInt32());

            foreach (var element in root.GetProperty("items").EnumerateArray())
            {
                all.Add(new ListedOccurrence(
                    element.GetProperty("occurrenceId").GetGuid(),
                    element.GetProperty("startsAt").GetDateTimeOffset()));
            }

            Assert.Equal((long)page * pageSize < total, hasNext);

            if (!hasNext)
            {
                break;
            }

            page++;
        }

        Assert.Equal(totalCount!.Value, all.Count);
        Assert.Equal(all.Count, all.Select(item => item.OccurrenceId).Distinct().Count());
        return (all, totalCount.Value);
    }

    /// <summary>
    /// Confere a ordenação esperada: <c>StartsAt</c> crescente e, em empate,
    /// <c>OccurrenceId</c> crescente (ordem ordinal do hex "N", igual à do
    /// Postgres para uuid).
    /// </summary>
    private static void AssertSortedByStartsAt(IReadOnlyList<ListedOccurrence> items)
    {
        for (var i = 1; i < items.Count; i++)
        {
            var previous = items[i - 1];
            var current = items[i];

            var comparison = previous.StartsAt.CompareTo(current.StartsAt);
            if (comparison == 0)
            {
                Assert.True(
                    string.CompareOrdinal(previous.OccurrenceId.ToString("N"), current.OccurrenceId.ToString("N")) < 0,
                    $"Empate de StartsAt fora de ordem por OccurrenceId na posição {i}.");
            }
            else
            {
                Assert.True(comparison < 0, $"StartsAt fora de ordem crescente na posição {i}.");
            }
        }
    }

    /// <summary>
    /// Insere uma partida (com o organizador dado) e uma ocorrência direto via
    /// <see cref="Fecha11DbContext"/>, contornando a validação de data
    /// futura do <c>POST</c>. Usa o mesmo tipo de catálogo (<c>Futsal</c> /
    /// <c>Recreativo</c> por padrão) que o seed da spec 0006.
    /// </summary>
    private static async Task<(Guid MatchId, Guid OccurrenceId)> InsertFixtureAsync(
        MatchTestFactory factory,
        Guid organizerId,
        DateTimeOffset startsAt,
        MatchStatus matchStatus = MatchStatus.Active,
        MatchOccurrenceStatus occurrenceStatus = MatchOccurrenceStatus.Active,
        Guid? occurrenceId = null,
        bool isFree = true,
        decimal? price = null,
        int totalCapacity = 10,
        string name = "Partida de teste",
        string sport = "Futsal",
        string level = "Recreativo")
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = name,
            SportCategoryId = sport,
            CompetitionLevelId = level,
            IsFree = isFree,
            PricePerParticipant = price,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = matchStatus,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var occurrence = new MatchOccurrence
        {
            Id = occurrenceId ?? Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = totalCapacity,
            MinimumPlayers = 1,
            Status = occurrenceStatus,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return (match.Id, occurrence.Id);
    }

    private static async Task SetOccurrenceStatusAsync(Fecha11DbContext db, List<Guid> occurrenceIds, MatchOccurrenceStatus status)
    {
        if (occurrenceIds.Count == 0)
        {
            return;
        }

        await db.Set<MatchOccurrence>()
            .Where(o => occurrenceIds.Contains(o.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.Status, status));
    }
}
