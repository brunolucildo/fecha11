using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>Suporte da listagem de solicitações/participantes (spec 0011, fatia 2).</summary>
internal static class ListReservationsTestSupport
{
    internal const string EmailNotVerifiedType = "https://fecha11.app/errors/email-not-verified";
    internal const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    internal const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";

    /// <summary>Base fixa para <c>CreatedAt</c>, sem fração de segundo (não depende da precisão do Postgres).</summary>
    internal static readonly DateTimeOffset BaseCreatedAt = new(2030, 1, 15, 12, 0, 0, TimeSpan.Zero);

    internal sealed record ListItem(Guid ReservationId, string DisplayName, string Status, DateTimeOffset CreatedAt, bool IsOrganizer);

    internal static async Task<(HttpStatusCode Status, string Raw)> GetListAsync(
        HttpClient client,
        Guid matchId,
        Guid occurrenceId,
        string? query,
        string? token)
    {
        var url = ReservationsPath(matchId, occurrenceId) + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    internal static string? ProblemTypeOf(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    internal static List<ListItem> ParseItems(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        return json.RootElement.GetProperty("items").EnumerateArray()
            .Select(item => new ListItem(
                item.GetProperty("reservationId").GetGuid(),
                item.GetProperty("displayName").GetString()!,
                item.GetProperty("status").GetString()!,
                item.GetProperty("createdAt").GetDateTimeOffset(),
                item.GetProperty("isOrganizer").GetBoolean()))
            .ToList();
    }

    internal static (int Page, int PageSize, bool HasNextPage) ParsePaging(string raw)
    {
        using var json = JsonDocument.Parse(raw);
        var root = json.RootElement;
        return (root.GetProperty("page").GetInt32(), root.GetProperty("pageSize").GetInt32(), root.GetProperty("hasNextPage").GetBoolean());
    }

    /// <summary>Reserva inserida direto no banco, com <c>CreatedAt</c> e <c>UpdatedAt</c> controlados pelo teste.</summary>
    internal static async Task<Guid> InsertReservationAsync(
        WebApplicationFactory<Program> factory,
        Guid occurrenceId,
        Guid userId,
        MatchReservationStatus status,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt)
    {
        var reservationId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = reservationId,
            OccurrenceId = occurrenceId,
            UserId = userId,
            Status = status,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        });
        await db.SaveChangesAsync();
        return reservationId;
    }

    /// <summary>
    /// Usuários mínimos gravados direto em <c>AspNetUsers</c>, sem perfil (o nome
    /// de exibição vira "Participante"). Para cenários com muitos solicitantes distintos.
    /// </summary>
    internal static async Task<List<(Guid Id, string Email)>> InsertBareUsersAsync(
        WebApplicationFactory<Program> factory,
        string prefix,
        int count)
    {
        var users = new List<(Guid Id, string Email)>(count);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        for (var i = 0; i < count; i++)
        {
            var email = UniqueEmail($"{prefix}{i:D2}");
            var normalized = email.ToUpperInvariant();
            var id = Guid.NewGuid();
            db.Users.Add(new ApplicationUser
            {
                Id = id,
                UserName = email,
                NormalizedUserName = normalized,
                Email = email,
                NormalizedEmail = normalized,
                SecurityStamp = Guid.NewGuid().ToString("N"),
            });
            users.Add((id, email));
        }

        await db.SaveChangesAsync();
        return users;
    }

    internal static async Task SetFullNameAsync(WebApplicationFactory<Program> factory, Guid userId, string fullName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<UserProfile>()
            .Where(profile => profile.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(profile => profile.FullName, fullName));
    }

    /// <summary>Ordem do desempate por <c>Id</c>: o Postgres compara uuid byte a byte, igual à ordem do texto hexadecimal.</summary>
    internal static IReadOnlyList<Guid> OrderByIdLikePostgres(IEnumerable<Guid> ids) =>
        ids.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToList();
}

/// <summary>
/// Integração de <c>GET /api/v1/matches/{id}/occurrences/{occurrenceId}/reservations</c>
/// (spec 0011, fatia 2, R1/R8) contra Postgres real.
/// </summary>
public sealed class ListReservationsTests
{
    private static string Organizer(string tag) => UniqueEmail($"lr-{tag}-org");

    [Fact]
    public async Task Without_token_returns_401()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("noauth");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            var (status, _) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, token: null);

            Assert.Equal(HttpStatusCode.Unauthorized, status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Unverified_user_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("unverified");
        var unverifiedEmail = UniqueEmail("lr-unverified-user");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, unverifiedToken);

            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal(ListReservationsTestSupport.EmailNotVerifiedType, ListReservationsTestSupport.ProblemTypeOf(raw));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    [Fact]
    public async Task Unknown_match_or_occurrence_of_another_match_returns_404_before_the_organizer_check()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("404");
        var playerEmail = UniqueEmail("lr-404-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var first = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var second = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            // Partida inexistente: 404 mesmo para quem não é organizador (não 403).
            var unknownMatch = await ListReservationsTestSupport.GetListAsync(client, Guid.NewGuid(), first.OccurrenceId, null, playerToken);
            Assert.Equal(HttpStatusCode.NotFound, unknownMatch.Status);
            Assert.Equal(ListReservationsTestSupport.MatchNotFoundType, ListReservationsTestSupport.ProblemTypeOf(unknownMatch.Raw));

            // Ocorrência inexistente na partida: 404 (inclusive para o organizador).
            var unknownOccurrence = await ListReservationsTestSupport.GetListAsync(client, first.MatchId, Guid.NewGuid(), null, organizerToken);
            Assert.Equal(HttpStatusCode.NotFound, unknownOccurrence.Status);
            Assert.Equal(ListReservationsTestSupport.MatchNotFoundType, ListReservationsTestSupport.ProblemTypeOf(unknownOccurrence.Raw));

            // Ocorrência de OUTRA partida na URL: 404, mesmo sendo do próprio organizador.
            var foreignOccurrence = await ListReservationsTestSupport.GetListAsync(client, first.MatchId, second.OccurrenceId, null, organizerToken);
            Assert.Equal(HttpStatusCode.NotFound, foreignOccurrence.Status);
            Assert.Equal(ListReservationsTestSupport.MatchNotFoundType, ListReservationsTestSupport.ProblemTypeOf(foreignOccurrence.Raw));

            var foreignOccurrenceAsPlayer = await ListReservationsTestSupport.GetListAsync(client, first.MatchId, second.OccurrenceId, null, playerToken);
            Assert.Equal(HttpStatusCode.NotFound, foreignOccurrenceAsPlayer.Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Common_user_gets_403_not_organizer_even_with_a_reservation_in_the_occurrence()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("notorg");
        var playerEmail = UniqueEmail("lr-notorg-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, playerToken);

            Assert.Equal(HttpStatusCode.Forbidden, status);
            Assert.Equal(ListReservationsTestSupport.NotOrganizerType, ListReservationsTestSupport.ProblemTypeOf(raw));
            Assert.DoesNotContain(playerId.ToString(), raw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Without_status_defaults_to_pending_only()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("default");
        var pendingEmail = UniqueEmail("lr-default-pending");
        var confirmedEmail = UniqueEmail("lr-default-confirmed");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var (confirmedId, _) = await CreateVerifiedUserAsync(factory, client, confirmedEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5);
            var pendingReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, confirmedId, MatchReservationStatus.Confirmed);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            var items = ListReservationsTestSupport.ParseItems(raw);
            Assert.Equal(new[] { pendingReservation }, items.Select(i => i.ReservationId).ToArray());
            Assert.All(items, i => Assert.Equal("Pending", i.Status));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, pendingEmail);
            await CleanupAsync(factory, confirmedEmail);
        }
    }

    [Fact]
    public async Task Confirmed_filter_lists_participants_and_marks_the_organizer_with_is_organizer_true()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("confirmed");
        var playerEmail = UniqueEmail("lr-confirmed-player");
        var pendingEmail = UniqueEmail("lr-confirmed-pending");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5);
            var playerReservation = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "status=Confirmed", organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            var items = ListReservationsTestSupport.ParseItems(raw);
            Assert.Equal(2, items.Count);
            Assert.All(items, i => Assert.Equal("Confirmed", i.Status));

            var organizerItem = Assert.Single(items, i => i.IsOrganizer);
            Assert.Equal("Organizador T.", organizerItem.DisplayName);
            Assert.Contains(items, i => i.ReservationId == playerReservation && !i.IsOrganizer);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, pendingEmail);
        }
    }

    [Theory]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    [InlineData("Removed")]
    [InlineData("pending")]
    [InlineData("confirmed")]
    [InlineData("abc")]
    public async Task Status_other_than_exact_pending_or_confirmed_returns_400(string status)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("badstatus");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            var (code, _) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, $"status={status}", organizerToken);

            Assert.Equal(HttpStatusCode.BadRequest, code);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Orders_by_created_at_ascending_then_by_id_when_created_at_is_identical()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("order");
        var userEmails = Enumerable.Range(0, 4).Select(i => UniqueEmail($"lr-order-{i}")).ToList();

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var userIds = new List<Guid>();
            foreach (var email in userEmails)
            {
                var (id, _) = await CreateVerifiedUserAsync(factory, client, email);
                userIds.Add(id);
            }

            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 9);
            var latest = ListReservationsTestSupport.BaseCreatedAt.AddMinutes(10);
            var tie = ListReservationsTestSupport.BaseCreatedAt;

            // Inserido fora de ordem de propósito: o mais recente primeiro, depois três com o mesmo CreatedAt.
            var latestId = await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, userIds[0], MatchReservationStatus.Pending, latest, latest);
            var tieIds = new List<Guid>
            {
                await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, userIds[1], MatchReservationStatus.Pending, tie, tie),
                await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, userIds[2], MatchReservationStatus.Pending, tie, tie),
                await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, userIds[3], MatchReservationStatus.Pending, tie, tie),
            };

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            var ids = ListReservationsTestSupport.ParseItems(raw).Select(i => i.ReservationId).ToList();
            var expected = ListReservationsTestSupport.OrderByIdLikePostgres(tieIds).Append(latestId).ToList();
            Assert.Equal(expected, ids);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            foreach (var email in userEmails)
            {
                await CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Pagination_uses_default_size_20_limits_to_50_and_reports_has_next_page()
    {
        const int count = 51;
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("page");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 60);
            bare = await ListReservationsTestSupport.InsertBareUsersAsync(factory, "lrpage", count);

            // Um minuto de diferença por linha: a ordem por CreatedAt é a ordem de inserção.
            var created = new List<Guid>();
            for (var i = 0; i < count; i++)
            {
                var at = ListReservationsTestSupport.BaseCreatedAt.AddMinutes(i);
                created.Add(await ListReservationsTestSupport.InsertReservationAsync(
                    factory, fixture.OccurrenceId, bare[i].Id, MatchReservationStatus.Pending, at, at));
            }

            var (defaultStatus, defaultRaw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);
            Assert.Equal(HttpStatusCode.OK, defaultStatus);
            Assert.Equal((1, 20, true), ListReservationsTestSupport.ParsePaging(defaultRaw));
            Assert.Equal(created.Take(20), ListReservationsTestSupport.ParseItems(defaultRaw).Select(i => i.ReservationId));

            var (page2Status, page2Raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "page=2", organizerToken);
            Assert.Equal(HttpStatusCode.OK, page2Status);
            Assert.Equal((2, 20, true), ListReservationsTestSupport.ParsePaging(page2Raw));
            Assert.Equal(created.Skip(20).Take(20), ListReservationsTestSupport.ParseItems(page2Raw).Select(i => i.ReservationId));

            var (page3Status, page3Raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "page=3", organizerToken);
            Assert.Equal(HttpStatusCode.OK, page3Status);
            Assert.Equal((3, 20, false), ListReservationsTestSupport.ParsePaging(page3Raw));
            Assert.Equal(created.Skip(40), ListReservationsTestSupport.ParseItems(page3Raw).Select(i => i.ReservationId));

            // pageSize acima de 50 é limitado a 50.
            var (bigStatus, bigRaw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "pageSize=200", organizerToken);
            Assert.Equal(HttpStatusCode.OK, bigStatus);
            Assert.Equal((1, 50, true), ListReservationsTestSupport.ParsePaging(bigRaw));
            Assert.Equal(50, ListReservationsTestSupport.ParseItems(bigRaw).Count);

            // Página 2 com pageSize 50: só o 51º item, sem próxima página.
            var (lastStatus, lastRaw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, "page=2&pageSize=50", organizerToken);
            Assert.Equal(HttpStatusCode.OK, lastStatus);
            Assert.Equal((2, 50, false), ListReservationsTestSupport.ParsePaging(lastRaw));
            Assert.Equal(new[] { created[50] }, ListReservationsTestSupport.ParseItems(lastRaw).Select(i => i.ReservationId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    [Fact]
    public async Task Invalid_page_and_page_size_are_normalized_like_match_listing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("norm");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            var cases = new (string Query, int Page, int PageSize)[]
            {
                ("page=abc", 1, 20),
                ("page=0", 1, 20),
                ("page=-3", 1, 20),
                ("pageSize=abc", 1, 20),
                ("pageSize=0", 1, 20),
                ("pageSize=-5", 1, 20),
                ("page=1&pageSize=50", 1, 50),
            };

            foreach (var (query, page, pageSize) in cases)
            {
                var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, query, organizerToken);
                Assert.True(status == HttpStatusCode.OK, $"{query} deveria ser 200, veio {(int)status}.");
                var paging = ListReservationsTestSupport.ParsePaging(raw);
                Assert.Equal((page, pageSize), (paging.Page, paging.PageSize));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Empty_list_returns_200_with_empty_items()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("empty");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            Assert.Equal(JsonValueKind.Array, json.RootElement.GetProperty("items").ValueKind);
            Assert.Equal(0, json.RootElement.GetProperty("items").GetArrayLength());
            Assert.False(json.RootElement.GetProperty("hasNextPage").GetBoolean());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Reading_past_occurrence_and_cancelled_match_still_returns_200_and_keeps_pending_listed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("closed");
        var playerEmail = UniqueEmail("lr-closed-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            var past = await ReservationTestSupport.InsertOccurrenceAsync(
                factory, organizerId, totalCapacity: 3, startsAt: DateTimeOffset.UtcNow.AddDays(-2));
            var pastReservation = await AddReviewReservationAsync(factory, past.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var (pastStatus, pastRaw) = await ListReservationsTestSupport.GetListAsync(client, past.MatchId, past.OccurrenceId, null, organizerToken);
            Assert.Equal(HttpStatusCode.OK, pastStatus);
            Assert.Equal(new[] { pastReservation }, ListReservationsTestSupport.ParseItems(pastRaw).Select(i => i.ReservationId));

            // Partida cancelada (P-B): a Pending continua listada e a leitura segue 200.
            var cancelled = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var cancelledReservation = await AddReviewReservationAsync(factory, cancelled.OccurrenceId, playerId, MatchReservationStatus.Pending);
            using (var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/matches/{cancelled.MatchId}/cancel"))
            {
                cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", organizerToken);
                using var cancelResponse = await client.SendAsync(cancelRequest);
                Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            }

            var (cancelledStatus, cancelledRaw) = await ListReservationsTestSupport.GetListAsync(client, cancelled.MatchId, cancelled.OccurrenceId, null, organizerToken);
            Assert.Equal(HttpStatusCode.OK, cancelledStatus);
            Assert.Equal(new[] { cancelledReservation }, ListReservationsTestSupport.ParseItems(cancelledRaw).Select(i => i.ReservationId));
            Assert.Equal(MatchReservationStatus.Pending, (await ReadRowAsync(factory, cancelledReservation)).Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Display_name_is_formatted_and_falls_back_to_participante_without_profile_or_name()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("names");
        var namedEmail = UniqueEmail("lr-named");
        var blankEmail = UniqueEmail("lr-blank");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (namedId, _) = await CreateVerifiedUserAsync(factory, client, namedEmail);
            var (blankId, _) = await CreateVerifiedUserAsync(factory, client, blankEmail);
            bare = await ListReservationsTestSupport.InsertBareUsersAsync(factory, "lrname", 1);
            await ListReservationsTestSupport.SetFullNameAsync(factory, namedId, "Rafa Mendes");
            await ListReservationsTestSupport.SetFullNameAsync(factory, blankId, "   ");

            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 6);
            var at = ListReservationsTestSupport.BaseCreatedAt;
            var namedRes = await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, namedId, MatchReservationStatus.Pending, at, at);
            var blankRes = await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, blankId, MatchReservationStatus.Pending, at.AddMinutes(1), at.AddMinutes(1));
            var bareRes = await ListReservationsTestSupport.InsertReservationAsync(factory, fixture.OccurrenceId, bare[0].Id, MatchReservationStatus.Pending, at.AddMinutes(2), at.AddMinutes(2));

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            var byId = ListReservationsTestSupport.ParseItems(raw).ToDictionary(i => i.ReservationId);
            Assert.Equal("Rafa M.", byId[namedRes].DisplayName);
            Assert.Equal("Participante", byId[blankRes].DisplayName);
            Assert.Equal("Participante", byId[bareRes].DisplayName);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, namedEmail);
            await CleanupAsync(factory, blankEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    [Fact]
    public async Task Created_at_is_the_request_time_not_updated_at()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("createdat");
        var playerEmail = UniqueEmail("lr-createdat-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            var created = ListReservationsTestSupport.BaseCreatedAt;
            var reservationId = await ListReservationsTestSupport.InsertReservationAsync(
                factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending, created, created.AddHours(3));

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            var item = Assert.Single(ListReservationsTestSupport.ParseItems(raw), i => i.ReservationId == reservationId);
            Assert.Equal(created, item.CreatedAt);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Raw_json_exposes_only_the_seven_item_fields_and_no_personal_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = Organizer("rawjson");
        var playerEmail = UniqueEmail("lr-rawjson-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            await ListReservationsTestSupport.SetFullNameAsync(factory, playerId, "Rafa Mendes");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);
            await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var (status, raw) = await ListReservationsTestSupport.GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, organizerToken);

            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            Assert.Equal(
                new[] { "hasNextPage", "items", "page", "pageSize" },
                json.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());

            var item = json.RootElement.GetProperty("items")[0];
            Assert.Equal(
                new[] { "createdAt", "displayName", "isOrganizer", "paymentStatus", "photoUrl", "reservationId", "status" },
                item.EnumerateObject().Select(p => p.Name).Order().ToArray());

            var lowered = raw.ToLowerInvariant();
            Assert.DoesNotContain("\"userid\"", lowered);
            Assert.DoesNotContain("\"email\"", lowered);
            Assert.DoesNotContain("\"phone\"", lowered);
            Assert.DoesNotContain("\"birthdate\"", lowered);
            Assert.DoesNotContain("\"address", lowered);
            Assert.DoesNotContain(playerEmail.ToLowerInvariant(), lowered);
            Assert.DoesNotContain(playerId.ToString(), raw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }
}
