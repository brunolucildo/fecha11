using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1 da spec 0038 (<c>.plans/0038-shareable-match-link-plan.md</c>): código curto
/// do link compartilhável (<c>Match.ShareCode</c>). Gerador puro, criação única e
/// série, unicidade no banco e imutabilidade em PATCH da partida e da ocorrência,
/// contra Postgres real. A migration não é testada aqui (a suíte não migra o banco).
/// </summary>
public sealed class MatchShareCodeTests
{
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
    private static readonly char[] ForbiddenSymbols = ['0', 'o', '1', 'l', 'i'];

    // ---------------------------------------------------------------------
    // 1. Gerador e validação (unidade pura, sem banco).
    // ---------------------------------------------------------------------
    [Fact]
    public void Generator_alphabet_is_the_documented_31_symbols_without_ambiguous_characters()
    {
        Assert.Equal(Alphabet, ShareCodeGenerator.Alphabet);
        Assert.Equal(8, ShareCodeGenerator.Length);
        Assert.Equal(31, ShareCodeGenerator.Alphabet.Length);
    }

    [Fact]
    public void Generator_produces_1000_unique_codes_of_length_8_from_the_alphabet_without_forbidden_symbols()
    {
        var codes = Enumerable.Range(0, 1000).Select(_ => ShareCodeGenerator.Generate()).ToList();

        Assert.All(codes, code => Assert.Equal(8, code.Length));
        Assert.All(codes, code => Assert.True(code.All(c => Alphabet.Contains(c)), $"Código fora do alfabeto: {code}"));
        Assert.All(codes, code => Assert.False(code.Any(c => ForbiddenSymbols.Contains(c)), $"Código com símbolo proibido: {code}"));
        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("abcd2345")]
    [InlineData("zyxwvutm")]
    public void IsValidFormat_accepts_a_valid_code(string code)
    {
        Assert.True(ShareCodeGenerator.IsValidFormat(code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abcdefg")] // 7 chars
    [InlineData("abcdefgh2")] // 9 chars
    [InlineData("ABCDEFGH")] // maiúsculas
    [InlineData("abcdef0h")] // 0
    [InlineData("abcdefoh")] // o
    [InlineData("abcdef1h")] // 1
    [InlineData("abcdefl2")] // l
    [InlineData("abcdefi2")] // i
    [InlineData("abcde fg")] // espaço (8 chars)
    public void IsValidFormat_rejects_null_empty_wrong_length_uppercase_forbidden_symbols_and_spaces(string? code)
    {
        Assert.False(ShareCodeGenerator.IsValidFormat(code));
    }

    [Theory]
    [InlineData("  AbCdEfGh  ", "abcdefgh")]
    [InlineData("abcd2345", "abcd2345")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Normalize_trims_and_lowercases_and_is_safe_with_null_or_empty(string? input, string expected)
    {
        Assert.Equal(expected, ShareCodeGenerator.Normalize(input));
    }

    // ---------------------------------------------------------------------
    // 6a. Partida nova em memória já nasce com código válido (sem banco).
    // ---------------------------------------------------------------------
    [Fact]
    public void New_match_without_explicit_share_code_is_born_with_a_valid_code()
    {
        var first = NewMatch(Guid.NewGuid(), "Sem código explícito");
        var second = NewMatch(Guid.NewGuid(), "Outra sem código explícito");

        Assert.True(ShareCodeGenerator.IsValidFormat(first.ShareCode));
        Assert.True(ShareCodeGenerator.IsValidFormat(second.ShareCode));
        Assert.NotEqual(first.ShareCode, second.ShareCode);
    }

    // ---------------------------------------------------------------------
    // 2. Criação de partida única: 201 com shareCode válido, igual ao persistido.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Single_match_creation_returns_201_with_valid_share_code_equal_to_persisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-single");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();
            var shareCode = json.RootElement.GetProperty("shareCode").GetString();

            Assert.True(ShareCodeGenerator.IsValidFormat(shareCode));
            Assert.Equal(shareCode, await ReadShareCodeAsync(factory, matchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 3. Série (3+ datas): um único código para a série inteira (um só Match).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Series_creation_gives_one_share_code_for_the_whole_series_equal_to_persisted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-series");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 3), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            var matchId = root.GetProperty("id").GetGuid();
            var shareCode = root.GetProperty("shareCode").GetString();

            Assert.Equal(3, root.GetProperty("occurrenceCount").GetInt32());
            Assert.True(ShareCodeGenerator.IsValidFormat(shareCode));
            Assert.Equal(shareCode, await ReadShareCodeAsync(factory, matchId));

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(1, await db.Set<Match>().CountAsync(m => m.OrganizerId == userId));
            Assert.Equal(1, await db.Set<Match>().CountAsync(m => m.ShareCode == shareCode));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 4. Duas partidas criadas têm códigos diferentes.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_created_matches_have_different_share_codes()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-two");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var first = await PostMatchAsync(client, ValidBody(), token);
            using var second = await PostMatchAsync(client, ValidBody(), token);

            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
            using var secondJson = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
            var firstCode = firstJson.RootElement.GetProperty("shareCode").GetString();
            var secondCode = secondJson.RootElement.GetProperty("shareCode").GetString();

            Assert.True(ShareCodeGenerator.IsValidFormat(firstCode));
            Assert.True(ShareCodeGenerator.IsValidFormat(secondCode));
            Assert.NotEqual(firstCode, secondCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 5. Editar a partida (PATCH) e uma ocorrência não altera o ShareCode.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Patching_match_and_occurrence_does_not_change_the_persisted_share_code()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-patch");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            // PATCH da partida única (sem série: em série o PATCH /matches/{id} exige escopo → 409).
            using var single = await PostMatchAsync(client, ValidBody(), token);
            Assert.Equal(HttpStatusCode.Created, single.StatusCode);
            using var singleJson = JsonDocument.Parse(await single.Content.ReadAsStringAsync());
            var singleId = singleJson.RootElement.GetProperty("id").GetGuid();
            var singleCode = singleJson.RootElement.GetProperty("shareCode").GetString();

            var matchEdit = ValidBody();
            matchEdit["name"] = "Pelada Editada Para Teste Do Codigo";
            using var patchedMatch = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{singleId}", matchEdit, token);
            Assert.Equal(HttpStatusCode.OK, patchedMatch.StatusCode);
            Assert.Equal(singleCode, await ReadShareCodeAsync(factory, singleId));

            // PATCH de uma ocorrência de uma série de 3.
            using var created = await PostMatchAsync(client, SeriesBody("Weekly", count: 3), token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();
            var shareCode = createdJson.RootElement.GetProperty("shareCode").GetString();
            var occurrence = ReadOccurrenceIds(createdJson.RootElement)[1];

            var occurrenceEdit = new Dictionary<string, object?>
            {
                ["startsAt"] = occurrence.StartsAt.AddHours(3),
                ["endsAt"] = occurrence.EndsAt.AddHours(3),
                ["totalCapacity"] = 12,
                ["minimumPlayers"] = 4,
            };
            using var patchedOccurrence = await SendJsonAsync(
                client,
                HttpMethod.Patch,
                $"{MatchesPath}/{matchId}/occurrences/{occurrence.OccurrenceId}",
                occurrenceEdit,
                token);
            Assert.Equal(HttpStatusCode.OK, patchedOccurrence.StatusCode);
            Assert.Equal(shareCode, await ReadShareCodeAsync(factory, matchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 6b. Índice único: dois Match com o mesmo ShareCode no banco → DbUpdateException.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Unique_index_rejects_two_matches_with_the_same_share_code()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("share-unique");

        try
        {
            var (userId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var code = ShareCodeGenerator.Generate();

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            db.Set<Match>().Add(NewMatch(userId, "Primeira com código", code));
            await db.SaveChangesAsync();

            db.Set<Match>().Add(NewMatch(userId, "Segunda com mesmo código", code));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------
    private static Match NewMatch(Guid organizerId, string name, string? shareCode = null)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = name,
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            ApprovalMode = MatchApprovalMode.Manual,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        if (shareCode is not null)
        {
            match.ShareCode = shareCode;
        }

        return match;
    }

    private static async Task<string?> ReadShareCodeAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.ShareCode).SingleAsync();
    }

    private static List<(Guid OccurrenceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt)> ReadOccurrenceIds(JsonElement root)
    {
        var list = new List<(Guid, DateTimeOffset, DateTimeOffset)>();
        foreach (var item in root.GetProperty("occurrences").EnumerateArray())
        {
            list.Add((
                item.GetProperty("occurrenceId").GetGuid(),
                item.GetProperty("startsAt").GetDateTimeOffset(),
                item.GetProperty("endsAt").GetDateTimeOffset()));
        }

        return list;
    }

    private static Task<HttpResponseMessage> SendJsonAsync(HttpClient client, HttpMethod method, string path, object body, string token)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }
}
