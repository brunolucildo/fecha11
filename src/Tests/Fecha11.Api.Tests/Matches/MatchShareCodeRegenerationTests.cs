using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0038, fatia 4 (R18): <c>POST /api/v1/matches/{id}/share-code/regenerate</c> contra Postgres real.
/// Cobre troca do código (antigo vira <c>404</c> uniforme na rota pública), série sem efeito em
/// datas/reservas, <c>403</c>/<c>404</c>/<c>401</c>/<c>409</c>, forja de <c>organizerId</c> no corpo,
/// rate limit por usuário (<c>ShareCodeRegeneration</c>) e unicidade do código após várias trocas.
/// Cada teste remove as próprias fixtures ao fim.
/// </summary>
public sealed class MatchShareCodeRegenerationTests
{
    private const string MatchCancelledType = "https://fecha11.app/errors/match-cancelled";
    private const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    private const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    private const string NotOrganizerDetail = "Só o organizador pode gerar um novo link desta pelada.";
    private const string CancelledDetail = "Não é possível gerar novo link de uma pelada cancelada.";
    private const string SharePath = "/api/v1/matches/share/";

    // ---------------------------------------------------------------------
    // 1. Organizador regenera: 200, código novo válido, persistido; antigo 404, novo 200.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Organizer_regenerates_to_a_new_valid_code_and_old_code_becomes_404_while_new_is_200()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-org");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, oldCode) = await CreateSingleMatchAsync(client, token);

            using var response = await RegenerateAsync(client, matchId, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonAsync(response);
            var newCode = json.RootElement.GetProperty("shareCode").GetString();

            Assert.True(ShareCodeGenerator.IsValidFormat(newCode));
            Assert.NotEqual(oldCode, newCode);
            Assert.Equal(newCode, await ReadShareCodeAsync(factory, matchId));

            using var oldResponse = await GetShareAsync(client, oldCode);
            Assert.Equal(HttpStatusCode.NotFound, oldResponse.StatusCode);
            Assert.Equal(MatchNotFoundType, await TypeAsync(oldResponse));

            using var newResponse = await GetShareAsync(client, newCode!);
            Assert.Equal(HttpStatusCode.OK, newResponse.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 2. Série de 3 ocorrências com reserva: nada além do código muda.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Regenerating_a_three_date_series_keeps_one_match_and_leaves_dates_capacity_price_status_and_reservations_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("regen-series-org");
        var attendeeEmail = UniqueEmail("regen-series-att");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (attendeeId, _) = await CreateVerifiedUserAsync(factory, client, attendeeEmail);

            using var created = await PostMatchAsync(client, SeriesBody("Weekly", count: 3), token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var createdJson = await JsonAsync(created);
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();
            var oldCode = createdJson.RootElement.GetProperty("shareCode").GetString();
            var firstOccurrenceId = createdJson.RootElement.GetProperty("occurrences")[0].GetProperty("occurrenceId").GetGuid();

            await InsertConfirmedReservationAsync(factory, firstOccurrenceId, attendeeId);

            var before = await SnapshotAsync(factory, matchId);

            using var response = await RegenerateAsync(client, matchId, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonAsync(response);
            var newCode = json.RootElement.GetProperty("shareCode").GetString();
            Assert.NotEqual(oldCode, newCode);

            Assert.Equal(before, await SnapshotAsync(factory, matchId));

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(1, await db.Set<Match>().CountAsync(m => m.OrganizerId == organizerId));
            Assert.Equal(3, await db.Set<MatchOccurrence>().CountAsync(o => o.MatchId == matchId));
            // A criação já grava a reserva do próprio organizador na data; conta só a do visitante inserida pelo teste.
            Assert.Equal(1, await db.Set<MatchReservation>().CountAsync(r => r.OccurrenceId == firstOccurrenceId && r.UserId == attendeeId));
        }
        finally
        {
            await CleanupAsync(factory, attendeeEmail);
            await CleanupAsync(factory, organizerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 3. Não organizador (403), inexistente (404), sem token (401), cancelada (409): código intacto.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Non_organizer_gets_403_and_share_code_is_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("regen-403-org");
        var otherEmail = UniqueEmail("regen-403-other");

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (matchId, code) = await CreateSingleMatchAsync(client, organizerToken);

            using var response = await RegenerateAsync(client, matchId, otherToken);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(NotOrganizerType, await TypeAsync(response));
            Assert.Equal(NotOrganizerDetail, await DetailAsync(response));
            Assert.Equal(code, await ReadShareCodeAsync(factory, matchId));
        }
        finally
        {
            await CleanupAsync(factory, otherEmail);
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Nonexistent_match_returns_404()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-404");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await RegenerateAsync(client, Guid.NewGuid(), token);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(MatchNotFoundType, await TypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Request_without_token_returns_401_and_share_code_is_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-401");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await CreateSingleMatchAsync(client, token);

            using var response = await client.PostAsync($"{MatchesPath}/{matchId}/share-code/regenerate", content: null);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(code, await ReadShareCodeAsync(factory, matchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelled_match_returns_409_match_cancelled_and_share_code_is_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-409");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, code) = await CreateSingleMatchAsync(client, token);

            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            using var response = await RegenerateAsync(client, matchId, token);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(MatchCancelledType, await TypeAsync(response));
            Assert.Equal(CancelledDetail, await DetailAsync(response));
            Assert.Equal(code, await ReadShareCodeAsync(factory, matchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 4. Duas trocas seguidas: códigos distintos entre si; o intermediário também vira 404.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_consecutive_regenerations_give_different_codes_and_the_intermediate_one_is_404_too()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-twice");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, original) = await CreateSingleMatchAsync(client, token);

            var first = await RegenerateAndReadCodeAsync(client, matchId, token);
            var second = await RegenerateAndReadCodeAsync(client, matchId, token);

            Assert.NotEqual(original, first);
            Assert.NotEqual(first, second);
            Assert.NotEqual(original, second);
            Assert.Equal(second, await ReadShareCodeAsync(factory, matchId));

            using var intermediate = await GetShareAsync(client, first);
            Assert.Equal(HttpStatusCode.NotFound, intermediate.StatusCode);
            Assert.Equal(MatchNotFoundType, await TypeAsync(intermediate));

            using var originalResponse = await GetShareAsync(client, original);
            Assert.Equal(HttpStatusCode.NotFound, originalResponse.StatusCode);

            using var current = await GetShareAsync(client, second);
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 5. organizerId forjado no corpo não troca o organizador.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Forged_organizer_id_in_body_does_not_change_who_the_organizer_is()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("regen-forge-org");
        var otherEmail = UniqueEmail("regen-forge-other");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (otherId, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (matchId, code) = await CreateSingleMatchAsync(client, organizerToken);
            var forgedBody = new Dictionary<string, object?> { ["organizerId"] = otherId };

            // Não organizador enviando organizerId de si mesmo (ou de outro) continua 403.
            using (var asOther = await PostWithBodyAsync(client, matchId, forgedBody, otherToken))
            {
                Assert.Equal(HttpStatusCode.Forbidden, asOther.StatusCode);
                Assert.Equal(NotOrganizerType, await TypeAsync(asOther));
            }

            Assert.Equal(code, await ReadShareCodeAsync(factory, matchId));

            // Organizador real com organizerId de outro: vale o claim, a partida segue com ele.
            using (var asOrganizer = await PostWithBodyAsync(client, matchId, forgedBody, organizerToken))
            {
                Assert.Equal(HttpStatusCode.OK, asOrganizer.StatusCode);
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(organizerId, match.OrganizerId);
            Assert.NotEqual(otherId, match.OrganizerId);
        }
        finally
        {
            await CleanupAsync(factory, otherEmail);
            await CleanupAsync(factory, organizerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 6. Rate limit por usuário: 3ª chamada do mesmo usuário → 429; outro usuário → 200 na janela.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Rate_limit_is_per_user_and_other_user_still_gets_200_in_the_same_window()
    {
        await using var factory = new ShareCodeRegenerationPermitFactory("2");
        using var client = factory.CreateClient();
        var userEmail = UniqueEmail("regen-rl-a");
        var otherEmail = UniqueEmail("regen-rl-b");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, userEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var (matchId, _) = await CreateSingleMatchAsync(client, token);
            var (otherMatchId, _) = await CreateSingleMatchAsync(client, otherToken);

            using (var first = await RegenerateAsync(client, matchId, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            using (var second = await RegenerateAsync(client, matchId, token))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            }

            using (var third = await RegenerateAsync(client, matchId, token))
            {
                Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
            }

            // Mesmo IP (TestServer), outro usuário, mesma janela: partição por usuário.
            using var otherResponse = await RegenerateAsync(client, otherMatchId, otherToken);
            Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, otherEmail);
            await CleanupAsync(factory, userEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 7. Unicidade após várias trocas em várias partidas (checagem no banco).
    //    Colisão forçada não é determinística sem uma costura de teste no sorteio; o que se
    //    verifica aqui é que nenhuma troca devolve um código que já existe no banco.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Repeated_regenerations_across_several_matches_never_produce_a_duplicate_code_in_the_database()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("regen-unique");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchIds = new List<Guid>();
            for (var i = 0; i < 3; i++)
            {
                var (matchId, _) = await CreateSingleMatchAsync(client, token);
                matchIds.Add(matchId);
            }

            var issued = new List<string>();
            foreach (var matchId in matchIds)
            {
                for (var round = 0; round < 3; round++)
                {
                    issued.Add(await RegenerateAndReadCodeAsync(client, matchId, token));
                }
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var stored = await db.Set<Match>().AsNoTracking().Where(m => matchIds.Contains(m.Id)).Select(m => m.ShareCode).ToListAsync();

            Assert.Equal(issued.Count, issued.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(matchIds.Count, stored.Distinct(StringComparer.Ordinal).Count());
            Assert.All(issued, code => Assert.True(ShareCodeGenerator.IsValidFormat(code)));
            var lastCode = issued[^1];
            Assert.Equal(1, await db.Set<Match>().CountAsync(m => m.ShareCode == lastCode));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers.
    // ---------------------------------------------------------------------
    private static async Task<(Guid MatchId, string ShareCode)> CreateSingleMatchAsync(HttpClient client, string token)
    {
        using var response = await PostMatchAsync(client, ValidBody(), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = await JsonAsync(response);
        return (json.RootElement.GetProperty("id").GetGuid(), json.RootElement.GetProperty("shareCode").GetString()!);
    }

    private static Task<HttpResponseMessage> RegenerateAsync(HttpClient client, Guid matchId, string token) =>
        PostWithBodyAsync(client, matchId, body: null, token);

    private static async Task<string> RegenerateAndReadCodeAsync(HttpClient client, Guid matchId, string token)
    {
        using var response = await RegenerateAsync(client, matchId, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await JsonAsync(response);
        return json.RootElement.GetProperty("shareCode").GetString()!;
    }

    private static Task<HttpResponseMessage> PostWithBodyAsync(HttpClient client, Guid matchId, object? body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{MatchesPath}/{matchId}/share-code/regenerate")
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> GetShareAsync(HttpClient client, string code) =>
        client.GetAsync(SharePath + code);

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static async Task<string?> TypeAsync(HttpResponseMessage response)
    {
        using var json = await JsonAsync(response);
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response)
    {
        using var json = await JsonAsync(response);
        return json.RootElement.TryGetProperty("detail", out var detail) ? detail.GetString() : null;
    }

    private static async Task<string?> ReadShareCodeAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.ShareCode).SingleAsync();
    }

    /// <summary>Estado das partidas e reservas, sem o código (que muda de propósito). Compara antes/depois.</summary>
    private static async Task<string> SnapshotAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        var occurrences = await db.Set<MatchOccurrence>().AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.Id)
            .Select(o => new
            {
                o.Id,
                o.StartsAt,
                o.EndsAt,
                o.TotalCapacity,
                o.MinimumPlayers,
                o.ConfirmedCount,
                o.ExternalConfirmedCount,
                o.Status,
            })
            .ToListAsync();
        var occurrenceIds = occurrences.Select(o => o.Id).ToList();
        var reservations = await db.Set<MatchReservation>().AsNoTracking()
            .Where(r => occurrenceIds.Contains(r.OccurrenceId))
            .OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.OccurrenceId, r.UserId, r.Status })
            .ToListAsync();

        return JsonSerializer.Serialize(new
        {
            match.Name,
            match.IsFree,
            match.PricePerParticipant,
            match.Status,
            match.OrganizerId,
            Occurrences = occurrences,
            Reservations = reservations,
        });
    }

    private static async Task InsertConfirmedReservationAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var now = DateTimeOffset.UtcNow;
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = MatchReservationStatus.Confirmed,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object? body, string token)
    {
        var request = new HttpRequestMessage(method, path)
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    /// <summary>Host com o limite <c>ShareCodeRegeneration</c> sobrescrito (mesmo padrão de <c>PublicSharePermitFactory</c>).</summary>
    private sealed class ShareCodeRegenerationPermitFactory(string permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:ShareCodeRegeneration:PermitLimit", permitLimit);
        }
    }
}
