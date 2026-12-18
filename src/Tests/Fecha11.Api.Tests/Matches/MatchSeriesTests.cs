using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Partidas com várias ocorrências (spec 0013, fatia 2) contra Postgres real:
/// escolha da ocorrência em detalhes/preview (<c>occurrenceId</c>), lista
/// <c>occurrences</c>, independência de vagas entre datas (O8), guarda
/// <c>series-scope-required</c> em PATCH/cancel (spec 0014; antes <c>series-not-supported</c>), ordenação da listagem
/// com série (A8) e ocultação das reservas do organizador em
/// <c>/me/reservations</c> (P-6). Séries são criadas pelo <c>POST</c> real.
/// </summary>
public sealed class MatchSeriesTests
{
    internal const string SeriesScopeRequiredType = "https://fecha11.app/errors/series-scope-required";
    internal const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    internal const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    internal const string MatchCancelledType = "https://fecha11.app/errors/match-cancelled";
    internal const string OccurrenceFullType = "https://fecha11.app/errors/occurrence-full";
    internal const string MyReservationsPath = "/api/v1/me/reservations";
    internal const string MyMatchesPath = "/api/v1/me/matches";
    private const int SeriesSize = 4;

    internal static readonly string[] ReservationSections = ["Confirmed", "Pending", "History", "Cancelled"];

    internal sealed record Occ(Guid Id, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

    internal sealed record Series(Guid MatchId, IReadOnlyList<Occ> Occurrences);

    internal sealed record Actor(Guid UserId, string Token, string Email);

    // ---------------------------------------------------------------------
    // (a) Detalhes — escolha da ocorrência, occurrences e regressão
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Details_without_occurrenceId_picks_nearest_future_active_occurrence()
    {
        var email = UniqueEmail("ser-det-next");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            var json = await GetDetailsJsonAsync(client, token, series.MatchId, null);

            Assert.Equal(series.Occurrences[0].Id, json.GetProperty("occurrenceId").GetGuid());
            Assert.Equal(series.Occurrences[0].StartsAt, json.GetProperty("startsAt").GetDateTimeOffset());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_without_occurrenceId_skips_past_first_occurrence_and_picks_next_future()
    {
        var email = UniqueEmail("ser-det-skip");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            await SetStartsAtAsync(factory, series.Occurrences[0].Id, DateTimeOffset.UtcNow.AddHours(-1));

            var json = await GetDetailsJsonAsync(client, token, series.MatchId, null);

            Assert.Equal(series.Occurrences[1].Id, json.GetProperty("occurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_without_occurrenceId_falls_back_to_latest_startsAt_when_all_are_past()
    {
        var email = UniqueEmail("ser-det-allpast");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            // Último início é o mais recente do passado: o fallback deve escolhê-lo (não a primeira).
            var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < series.Occurrences.Count; i++)
            {
                await SetStartsAtAsync(factory, series.Occurrences[i].Id, now.AddHours(-(series.Occurrences.Count - i)));
            }

            var json = await GetDetailsJsonAsync(client, token, series.MatchId, null);

            Assert.Equal(series.Occurrences[^1].Id, json.GetProperty("occurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_with_valid_occurrenceId_reflects_the_chosen_occurrence_including_my_reservation()
    {
        var organizerEmail = UniqueEmail("ser-det-org");
        var playerEmail = UniqueEmail("ser-det-pl");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var body = SeriesBody("Weekly", count: SeriesSize);
            body["approvalMode"] = "Automatic";
            var series = await CreateSeriesAsync(client, organizer.Token, body);

            var chosen = series.Occurrences[2];
            var other = series.Occurrences[0];

            // Jogador reserva só a ocorrência escolhida (aprovação automática: Confirmed).
            var reserved = await ReserveAsync(client, series.MatchId, chosen.Id, player.Token);
            Assert.Equal("Confirmed", reserved.ReservationStatus);

            var playerOnChosen = await GetDetailsJsonAsync(client, player.Token, series.MatchId, $"occurrenceId={chosen.Id}");
            Assert.Equal(chosen.Id, playerOnChosen.GetProperty("occurrenceId").GetGuid());
            Assert.Equal(chosen.StartsAt, playerOnChosen.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(chosen.EndsAt, playerOnChosen.GetProperty("endsAt").GetDateTimeOffset());
            Assert.Equal(8, playerOnChosen.GetProperty("availableSlots").GetInt32()); // 10 - (organizador + jogador)
            Assert.Equal(2, playerOnChosen.GetProperty("confirmedCount").GetInt32());
            Assert.Equal("Confirmed", playerOnChosen.GetProperty("myReservationStatus").GetString());
            Assert.Equal(reserved.ReservationId, playerOnChosen.GetProperty("myReservationId").GetGuid());
            Assert.False(playerOnChosen.GetProperty("isOrganizer").GetBoolean());

            var playerOnOther = await GetDetailsJsonAsync(client, player.Token, series.MatchId, $"occurrenceId={other.Id}");
            Assert.Equal(other.Id, playerOnOther.GetProperty("occurrenceId").GetGuid());
            Assert.Equal(9, playerOnOther.GetProperty("availableSlots").GetInt32());
            Assert.Equal(1, playerOnOther.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(JsonValueKind.Null, playerOnOther.GetProperty("myReservationStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, playerOnOther.GetProperty("myReservationId").ValueKind);

            // Organizador: isOrganizer true e a própria reserva de cada data (ids distintos).
            var organizerOnChosen = await GetDetailsJsonAsync(client, organizer.Token, series.MatchId, $"occurrenceId={chosen.Id}");
            var organizerOnOther = await GetDetailsJsonAsync(client, organizer.Token, series.MatchId, $"occurrenceId={other.Id}");
            Assert.True(organizerOnChosen.GetProperty("isOrganizer").GetBoolean());
            Assert.True(organizerOnOther.GetProperty("isOrganizer").GetBoolean());
            Assert.Equal("Confirmed", organizerOnChosen.GetProperty("myReservationStatus").GetString());

            var organizerReservationOnChosen = await ReadReservationIdAsync(factory, chosen.Id, organizer.UserId);
            var organizerReservationOnOther = await ReadReservationIdAsync(factory, other.Id, organizer.UserId);
            Assert.Equal(organizerReservationOnChosen, organizerOnChosen.GetProperty("myReservationId").GetGuid());
            Assert.Equal(organizerReservationOnOther, organizerOnOther.GetProperty("myReservationId").GetGuid());
            Assert.NotEqual(organizerReservationOnChosen, organizerReservationOnOther);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Details_with_invalid_missing_or_foreign_occurrenceId_returns_404_match_not_found(string badOccurrenceId)
    {
        var email = UniqueEmail("ser-det-bad");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            using var response = await GetRawAsync(client, token, $"{MatchesPath}/{series.MatchId}?occurrenceId={badOccurrenceId}");
            await AssertProblemAsync(response, HttpStatusCode.NotFound, MatchNotFoundType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_with_occurrenceId_of_another_match_returns_404_match_not_found()
    {
        var email = UniqueEmail("ser-det-foreign");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var otherMatch = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: 2));

            using var response = await GetRawAsync(
                client,
                token,
                $"{MatchesPath}/{series.MatchId}?occurrenceId={otherMatch.Occurrences[0].Id}");
            await AssertProblemAsync(response, HttpStatusCode.NotFound, MatchNotFoundType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_occurrences_list_is_always_present_sorted_and_free_of_third_party_data()
    {
        var email = UniqueEmail("ser-det-list");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            var json = await GetDetailsJsonAsync(client, token, series.MatchId, null);

            Assert.Equal(SeriesSize, json.GetProperty("occurrenceCount").GetInt32());
            var items = json.GetProperty("occurrences").EnumerateArray().ToList();
            Assert.Equal(SeriesSize, items.Count);

            foreach (var item in items)
            {
                Assert.Equal(
                    new[] { "availableSlots", "occurrenceId", "prefilledSlots", "startsAt", "status" },
                    item.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
                Assert.Equal("Active", item.GetProperty("status").GetString());
                Assert.Equal(9, item.GetProperty("availableSlots").GetInt32());
            }

            var ids = items.Select(i => i.GetProperty("occurrenceId").GetGuid()).ToList();
            Assert.Equal(series.Occurrences.Select(o => o.Id), ids);
            var starts = items.Select(i => i.GetProperty("startsAt").GetDateTimeOffset()).ToList();
            Assert.Equal(starts.OrderBy(s => s).ToList(), starts);

            // Itens de occurrences sem dados de terceiros nem de localização (o endereço do topo é do organizador, R10).
            var raw = json.GetProperty("occurrences").GetRawText();
            foreach (var forbidden in new[] { "organizerId", "userId", "latitude", "longitude", "coordinates", "email", "street", "zipCode", "addressStreet", "addressZipCode" })
            {
                Assert.DoesNotContain($"\"{forbidden}\"", raw, StringComparison.Ordinal);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_of_single_match_are_unchanged_regression_with_one_occurrence()
    {
        var email = UniqueEmail("ser-det-single");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));
            var matchId = single.MatchId;

            var withoutParam = await GetDetailsJsonAsync(client, token, matchId, null);
            var withParam = await GetDetailsJsonAsync(client, token, matchId, $"occurrenceId={single.Occurrences[0].Id}");

            // Mesmo conjunto de campos de antes da 0013, acrescido de occurrenceCount/occurrences.
            var expectedKeys = new[]
            {
                "address", "additionalInstructions", "approvalMode", "availableSlots", "city", "competitionLevelId",
                "confirmedCount", "confirmedParticipants", "coverImageSource", "coverImageUrl", "description", "distanceKm", "endsAt", "isFree", "isOrganizer",
                "matchId", "maxAge", "minAge", "minimumPlayers", "myLastOutcome", "myPaymentStatus", "myReservationId",
                "myReservationStatus", "name", "neighborhood", "occurrenceCount", "occurrenceId", "occurrenceStatus", "occurrences",
                "organizerDisplayName", "organizerRating", "placeImageUsed", "prefilledSlots", "pricePerParticipant", "shareCode", "sportCategoryId", "startsAt", "state", "totalCapacity",
            };
            Assert.Equal(expectedKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray(), withoutParam.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            Assert.Equal(single.Occurrences[0].Id, withoutParam.GetProperty("occurrenceId").GetGuid());
            Assert.Equal(1, withoutParam.GetProperty("occurrenceCount").GetInt32());
            Assert.Equal(1, withoutParam.GetProperty("occurrences").GetArrayLength());
            Assert.Equal(withoutParam.GetProperty("occurrences")[0].GetProperty("occurrenceId").GetGuid(), single.Occurrences[0].Id);
            Assert.Equal(withoutParam.GetProperty("startsAt").GetDateTimeOffset(), withParam.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(withoutParam.GetProperty("occurrenceId").GetGuid(), withParam.GetProperty("occurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_of_cancelled_single_match_still_return_410()
    {
        var email = UniqueEmail("ser-det-410");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));

            using var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{single.MatchId}/cancel", null, token);
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            using var response = await GetRawAsync(client, token, $"{MatchesPath}/{single.MatchId}");
            await AssertProblemAsync(response, HttpStatusCode.Gone, MatchCancelledType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (b) Preview — occurrenceId, startsAt, sem lista nem contagens
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Preview_with_occurrenceId_returns_that_occurrence_startsAt_without_lists_or_counts()
    {
        var email = UniqueEmail("ser-prev");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var chosen = series.Occurrences[2];

            using var response = await SendAsync(client, HttpMethod.Get, $"{MatchesPath}/{series.MatchId}/preview?occurrenceId={chosen.Id}", null, null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(chosen.StartsAt, json.RootElement.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(
                new[] { "coverImageUrl", "name", "sportCategoryId", "startsAt" },
                json.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Preview_without_occurrenceId_returns_nearest_future_occurrence()
    {
        var email = UniqueEmail("ser-prev-def");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            using var response = await SendAsync(client, HttpMethod.Get, $"{MatchesPath}/{series.MatchId}/preview", null, null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(series.Occurrences[0].StartsAt, json.RootElement.GetProperty("startsAt").GetDateTimeOffset());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("FOREIGN")]
    public async Task Preview_with_invalid_or_foreign_occurrenceId_returns_404(string kind)
    {
        var email = UniqueEmail("ser-prev-bad");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var value = kind == "FOREIGN"
                ? (await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: 2))).Occurrences[0].Id.ToString()
                : kind;

            using var response = await SendAsync(client, HttpMethod.Get, $"{MatchesPath}/{series.MatchId}/preview?occurrenceId={value}", null, null);
            await AssertProblemAsync(response, HttpStatusCode.NotFound, MatchNotFoundType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (c) Independência entre ocorrências (O8)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Reserving_one_occurrence_changes_only_that_occurrence_and_cancel_frees_only_it()
    {
        var organizerEmail = UniqueEmail("ser-ind-org");
        var playerEmail = UniqueEmail("ser-ind-pl");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var body = SeriesBody("Weekly", count: SeriesSize);
            body["approvalMode"] = "Automatic";
            var series = await CreateSeriesAsync(client, organizer.Token, body);
            var target = series.Occurrences[1];

            var reserved = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, reserved.Status);

            await AssertOnlyOccurrenceChangedAsync(factory, client, organizer.Token, series, target.Id, expectedConfirmed: 2);

            // Cancelamento pelo participante devolve a vaga só na ocorrência reservada.
            using var cancel = await SendAsync(
                client,
                HttpMethod.Post,
                $"{ReservationsPath(series.MatchId, target.Id)}/{reserved.ReservationId}/cancel",
                null,
                player.Token);
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            await AssertOnlyOccurrenceChangedAsync(factory, client, organizer.Token, series, target.Id, expectedConfirmed: 1);
            foreach (var occ in series.Occurrences)
            {
                var state = await AssertInvariantAsync(factory, occ.Id);
                Assert.Equal(1, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Full_occurrence_does_not_block_reservation_in_another_occurrence_of_the_series()
    {
        var organizerEmail = UniqueEmail("ser-full-org");
        var firstEmail = UniqueEmail("ser-full-a");
        var secondEmail = UniqueEmail("ser-full-b");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var first = await CreateActorAsync(factory, client, firstEmail);
            var second = await CreateActorAsync(factory, client, secondEmail);

            // Capacidade 2 = organizador + 1 jogador: lota com um único jogador.
            var body = SeriesBody("Weekly", count: 3);
            body["approvalMode"] = "Automatic";
            body["totalCapacity"] = 2;
            body["minimumPlayers"] = 1;
            var series = await CreateSeriesAsync(client, organizer.Token, body);
            var full = series.Occurrences[1];
            var open = series.Occurrences[0];

            var fill = await ReserveAsync(client, series.MatchId, full.Id, first.Token);
            Assert.Equal(HttpStatusCode.Created, fill.Status);
            Assert.Equal("Confirmed", fill.ReservationStatus);

            var blocked = await ReserveAsync(client, series.MatchId, full.Id, second.Token);
            Assert.Equal(HttpStatusCode.Conflict, blocked.Status);
            Assert.Equal(OccurrenceFullType, blocked.ProblemType);

            var elsewhere = await ReserveAsync(client, series.MatchId, open.Id, second.Token);
            Assert.Equal(HttpStatusCode.Created, elsewhere.Status);
            Assert.Equal("Confirmed", elsewhere.ReservationStatus);

            var fullState = await AssertInvariantAsync(factory, full.Id);
            Assert.Equal(2, fullState.ConfirmedCount);
            var openState = await AssertInvariantAsync(factory, open.Id);
            Assert.Equal(2, openState.ConfirmedCount);
            var untouched = await AssertInvariantAsync(factory, series.Occurrences[2].Id);
            Assert.Equal(1, untouched.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, firstEmail);
            await CleanupAsync(factory, secondEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (d) Guarda series-scope-required (spec 0014, substitui series-not-supported da 0013) e regressão de partida única
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Patch_of_series_returns_409_series_scope_required()
    {
        var email = UniqueEmail("ser-g-patch");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            var body = ValidBody();
            body["name"] = "Nome novo da série";
            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, SeriesScopeRequiredType);
            await AssertNameUnchangedAsync(factory, series.MatchId, "  Pelada da Quarta  ");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Patch_of_series_with_invalid_body_returns_409_not_400()
    {
        var email = UniqueEmail("ser-g-invalid");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            // Corpo com regra de negócio violada (capacidade zero). Justificativa (spec 0014,
            // O1): a guarda series-scope-required roda ANTES de validação e geocoder, então
            // uma partida com várias datas responde 409 mesmo com corpo inválido, e não 400.
            // Isso impede que o organizador descubra a regra da série só depois de corrigir o corpo.
            var body = ValidBody();
            body["totalCapacity"] = 0;
            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, SeriesScopeRequiredType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Patch_of_series_with_new_address_returns_409_and_never_calls_geocoder()
    {
        var geocoder = new CountingGeocoder();
        var email = UniqueEmail("ser-g-geo");
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var callsBefore = geocoder.Calls;

            var body = ValidBody();
            body["addressStreet"] = "Avenida Atlântica, 500";
            body["addressNeighborhood"] = "Copacabana";
            body["addressCity"] = "Rio de Janeiro";
            body["addressState"] = "RJ";
            body["addressZipCode"] = "22021001";
            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, SeriesScopeRequiredType);
            Assert.Equal(callsBefore, geocoder.Calls);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancel_of_series_returns_409_and_keeps_every_occurrence_active()
    {
        var email = UniqueEmail("ser-g-cancel");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            using var response = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/cancel", null, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, SeriesScopeRequiredType);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == series.MatchId);
            Assert.Equal(MatchStatus.Active, match.Status);
            var statuses = await db.Set<MatchOccurrence>().AsNoTracking()
                .Where(o => o.MatchId == series.MatchId)
                .Select(o => o.Status)
                .ToListAsync();
            Assert.Equal(SeriesSize, statuses.Count(s => s == MatchOccurrenceStatus.Active));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Ownership_and_existence_checks_come_before_series_guard()
    {
        var organizerEmail = UniqueEmail("ser-g-own");
        var intruderEmail = UniqueEmail("ser-g-intr");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var intruder = await CreateActorAsync(factory, client, intruderEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));

            var body = ValidBody();
            using (var patchByOther = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}", body, intruder.Token))
            {
                await AssertProblemAsync(patchByOther, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            using (var cancelByOther = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/cancel", null, intruder.Token))
            {
                await AssertProblemAsync(cancelByOther, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            var unknown = Guid.NewGuid();
            using (var patchUnknown = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{unknown}", body, organizer.Token))
            {
                await AssertProblemAsync(patchUnknown, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var cancelUnknown = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{unknown}/cancel", null, organizer.Token))
            {
                await AssertProblemAsync(cancelUnknown, HttpStatusCode.NotFound, MatchNotFoundType);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, intruderEmail);
        }
    }

    [Fact]
    public async Task Single_match_patch_and_cancel_keep_working_as_before()
    {
        var geocoder = new CountingGeocoder();
        var email = UniqueEmail("ser-g-single");
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));

            var body = ValidBody();
            body["name"] = "Partida única editada";
            using (var patch = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{single.MatchId}", body, token))
            {
                Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
                using var json = JsonDocument.Parse(await patch.Content.ReadAsStringAsync());
                Assert.Equal(1, json.RootElement.GetProperty("occurrenceCount").GetInt32());
                Assert.Equal(1, json.RootElement.GetProperty("occurrences").GetArrayLength());
            }

            using (var invalid = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{single.MatchId}", new { }, token))
            {
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            }

            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{single.MatchId}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            using (var again = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{single.MatchId}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (e) Listagem com série (A8)
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("Recent")]
    [InlineData("Distance")]
    public async Task Series_occurrences_keep_startsAt_order_in_listing_with_same_CreatedAt_and_location(string sortBy)
    {
        // Localização própria (fora do ponto usado pelos outros testes) para o filtro por raio isolar esta série.
        var geocoder = new StubAddressGeocoder(_ => new GeocodingResult(Latitude: -20.4321, Longitude: -40.1234));
        var email = UniqueEmail("ser-list");
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: 6));
            var expectedIds = series.Occurrences.Select(o => o.Id).ToHashSet();

            for (var run = 0; run < 3; run++)
            {
                var listed = await ReadListingForSeriesAsync(client, token, sortBy, series.MatchId);

                Assert.Equal(6, listed.Count);
                Assert.Equal(expectedIds, listed.Select(i => i.OccurrenceId).ToHashSet());
                Assert.Equal(
                    series.Occurrences.Select(o => o.StartsAt).ToList(),
                    listed.Select(i => i.StartsAt).ToList());
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (f) P-6: reservas do organizador nas próprias ocorrências ficam fora de /me/reservations
    // ---------------------------------------------------------------------

    [Fact]
    public async Task P6_organizer_reservations_in_own_series_are_hidden_from_me_reservations_but_visible_in_me_matches()
    {
        // P-6 da 0013: reservas do organizador nas próprias ocorrências são ocultadas.
        var organizerEmail = UniqueEmail("ser-p6-org");
        var playerEmail = UniqueEmail("ser-p6-pl");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var body = SeriesBody("Weekly", count: SeriesSize);
            body["approvalMode"] = "Automatic";
            var series = await CreateSeriesAsync(client, organizer.Token, body);

            var playerReservation = await ReserveAsync(client, series.MatchId, series.Occurrences[0].Id, player.Token);
            Assert.Equal("Confirmed", playerReservation.ReservationStatus);

            // Organizador: nenhuma seção de /me/reservations mostra a série.
            foreach (var section in ReservationSections)
            {
                var items = await ReadMyReservationsAsync(client, organizer.Token, section);
                Assert.DoesNotContain(items, i => i.GetProperty("matchId").GetGuid() == series.MatchId);
            }

            // Mas /me/matches (organizador) lista as quatro datas.
            var organizedActive = await ReadMyMatchesAsync(client, organizer.Token, "Active");
            var organizedForSeries = organizedActive
                .Where(i => i.GetProperty("matchId").GetGuid() == series.MatchId)
                .Select(i => i.GetProperty("occurrenceId").GetGuid())
                .ToHashSet();
            Assert.Equal(series.Occurrences.Select(o => o.Id).ToHashSet(), organizedForSeries);

            // Jogador comum continua vendo a própria reserva na seção Confirmed.
            var playerConfirmed = await ReadMyReservationsAsync(client, player.Token, "Confirmed");
            var mine = Assert.Single(playerConfirmed, i => i.GetProperty("matchId").GetGuid() == series.MatchId);
            Assert.Equal(playerReservation.ReservationId, mine.GetProperty("reservationId").GetGuid());
            Assert.Equal(series.Occurrences[0].Id, mine.GetProperty("occurrenceId").GetGuid());
            Assert.False(mine.GetProperty("isOrganizer").GetBoolean());
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // (g) RecurrenceValidation: ano absurdo vira 400 em StartsAt, nunca 500
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("Single", null, null)]
    [InlineData("Weekly", null, null)]
    [InlineData("Monthly", "9999-12-31", 5)]
    public async Task Start_near_year_9999_is_rejected_with_400_on_StartsAt_never_500(string type, string? endDate, int? count)
    {
        var email = UniqueEmail("ser-year");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var start = new DateTimeOffset(9999, 12, 30, 23, 0, 0, TimeSpan.FromHours(-3));
            var body = SeriesBody(type, endDate, count);
            body["startsAt"] = start;
            body["endsAt"] = start.AddHours(2);

            using var response = await PostMatchAsync(client, body, token);

            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(problem.RootElement.TryGetProperty("errors", out var errors), "Problem Details sem 'errors'.");
            Assert.Contains(
                errors.EnumerateObject(),
                property => property.Name.EndsWith("StartsAt", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // (f) Leituras após cancelar uma data (spec 0014, R5/A10/O3/O4)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Preview_of_cancelled_occurrence_returns_404_identical_to_unknown_occurrence()
    {
        var email = UniqueEmail("ser-prev-canc");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var cancelled = series.Occurrences[1].Id;

            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/occurrences/{cancelled}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            // Data cancelada de série ativa responde igual a uma data inexistente (sem vazar que ela existiu).
            using var cancelledPreview = await GetRawAsync(client, token, $"{MatchesPath}/{series.MatchId}/preview?occurrenceId={cancelled}");
            using var unknownPreview = await GetRawAsync(client, token, $"{MatchesPath}/{series.MatchId}/preview?occurrenceId={Guid.NewGuid()}");

            Assert.Equal(HttpStatusCode.NotFound, cancelledPreview.StatusCode);
            Assert.Equal(unknownPreview.StatusCode, cancelledPreview.StatusCode);
            Assert.Equal(await ProblemShapeAsync(unknownPreview), await ProblemShapeAsync(cancelledPreview));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_expose_occurrenceStatus_and_a_cancelled_date_still_returns_200()
    {
        var email = UniqueEmail("ser-det-status");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var cancelled = series.Occurrences[1].Id;

            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/occurrences/{cancelled}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var active = await GetDetailsJsonAsync(client, token, series.MatchId, $"occurrenceId={series.Occurrences[0].Id}");
            Assert.Equal("Active", active.GetProperty("occurrenceStatus").GetString());

            // Detalhes da data cancelada seguem acessíveis (200), com o status dela.
            var cancelledDetails = await GetDetailsJsonAsync(client, token, series.MatchId, $"occurrenceId={cancelled}");
            Assert.Equal("Cancelled", cancelledDetails.GetProperty("occurrenceStatus").GetString());
            Assert.Equal(cancelled, cancelledDetails.GetProperty("occurrenceId").GetGuid());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_without_occurrenceId_fall_back_to_last_not_cancelled_when_every_future_date_is_cancelled()
    {
        var email = UniqueEmail("ser-det-fallback");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            // Duas datas passadas ainda Active (a 2ª é a última não cancelada); as duas futuras canceladas.
            await SetStartsAtAsync(factory, series.Occurrences[0].Id, DateTimeOffset.UtcNow.AddDays(-3));
            await SetStartsAtAsync(factory, series.Occurrences[1].Id, DateTimeOffset.UtcNow.AddDays(-2));
            foreach (var future in series.Occurrences.Skip(2))
            {
                using var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/occurrences/{future.Id}/cancel", null, token);
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            // OccurrenceSelection.Choose (spec 0014, O4): sem futura ativa, cai na última não cancelada.
            var json = await GetDetailsJsonAsync(client, token, series.MatchId, null);
            Assert.Equal(series.Occurrences[1].Id, json.GetProperty("occurrenceId").GetGuid());
            Assert.Equal("Active", json.GetProperty("occurrenceStatus").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    internal static async Task<string> ProblemShapeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        return string.Join("|", new[] { "type", "title", "status" }
            .Select(property => root.TryGetProperty(property, out var value) ? value.ToString() : "-"));
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    internal static async Task<Actor> CreateActorAsync(MatchTestFactory factory, HttpClient client, string email)
    {
        var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
        await SetBirthDateAsync(factory, userId, new DateOnly(1990, 1, 1));
        return new Actor(userId, token, email);
    }

    internal static async Task<Series> CreateSeriesAsync(HttpClient client, string token, Dictionary<string, object?> body)
    {
        using var response = await PostMatchAsync(client, body, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        var occurrences = root.GetProperty("occurrences").EnumerateArray()
            .Select(o => new Occ(
                o.GetProperty("occurrenceId").GetGuid(),
                o.GetProperty("startsAt").GetDateTimeOffset(),
                o.GetProperty("endsAt").GetDateTimeOffset()))
            .ToList();
        return new Series(root.GetProperty("id").GetGuid(), occurrences);
    }

    internal static Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? body,
        string? token)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static Task<HttpResponseMessage> GetRawAsync(HttpClient client, string token, string url) =>
        SendAsync(client, HttpMethod.Get, url, null, token);

    internal static async Task<JsonElement> GetDetailsJsonAsync(HttpClient client, string token, Guid matchId, string? query)
    {
        var url = $"{MatchesPath}/{matchId}" + (query is null ? string.Empty : "?" + query);
        using var response = await GetRawAsync(client, token, url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    internal static async Task<(HttpStatusCode Status, string? ProblemType, string? ReservationStatus, Guid ReservationId)> ReserveAsync(
        HttpClient client,
        Guid matchId,
        Guid occurrenceId,
        string token)
    {
        using var response = await PostReservationAsync(client, matchId, occurrenceId, token);
        var outcome = await ReadOutcomeAsync(response);
        return (outcome.Status, outcome.ProblemType, outcome.ReservationStatus, outcome.ReservationId ?? Guid.Empty);
    }

    internal static async Task<Guid> ReadReservationIdAsync(MatchTestFactory factory, Guid occurrenceId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
            .Select(r => r.Id)
            .SingleAsync();
    }

    internal static async Task SetStartsAtAsync(MatchTestFactory factory, Guid occurrenceId, DateTimeOffset startsAt)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var updated = await db.Set<MatchOccurrence>()
            .Where(o => o.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.StartsAt, startsAt));
        Assert.Equal(1, updated);
    }

    internal static async Task AssertNameUnchangedAsync(MatchTestFactory factory, Guid matchId, string expectedName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        Assert.Equal(expectedName.Trim(), match.Name);
    }

    /// <summary>
    /// Confere, para todas as ocorrências da série, <c>ConfirmedCount</c> e
    /// <c>availableSlots</c> (pela API) e o invariante do banco: só
    /// <paramref name="changedOccurrenceId"/> tem <paramref name="expectedConfirmed"/>.
    /// </summary>
    internal static async Task AssertOnlyOccurrenceChangedAsync(
        MatchTestFactory factory,
        HttpClient client,
        string organizerToken,
        Series series,
        Guid changedOccurrenceId,
        int expectedConfirmed)
    {
        foreach (var occ in series.Occurrences)
        {
            var state = await AssertInvariantAsync(factory, occ.Id);
            var expected = occ.Id == changedOccurrenceId ? expectedConfirmed : 1;
            Assert.Equal(expected, state.ConfirmedCount);
            Assert.Equal(10 - expected, state.TotalCapacity - state.ConfirmedCount);

            var json = await GetDetailsJsonAsync(client, organizerToken, series.MatchId, $"occurrenceId={occ.Id}");
            Assert.Equal(expected, json.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(10 - expected, json.GetProperty("availableSlots").GetInt32());
        }
    }

    internal static async Task<List<(Guid OccurrenceId, DateTimeOffset StartsAt)>> ReadListingForSeriesAsync(
        HttpClient client,
        string token,
        string sortBy,
        Guid matchId)
    {
        var all = new List<(Guid OccurrenceId, DateTimeOffset StartsAt)>();
        var seen = new HashSet<Guid>();
        for (var page = 1; page <= 20; page++)
        {
            using var response = await GetRawAsync(
                client,
                token,
                $"{MatchesPath}?lat=-20.4321&lng=-40.1234&radiusKm=1&sortBy={sortBy}&page={page}&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
            {
                if (item.GetProperty("matchId").GetGuid() != matchId)
                {
                    continue;
                }

                var occurrenceId = item.GetProperty("occurrenceId").GetGuid();
                if (seen.Add(occurrenceId))
                {
                    all.Add((occurrenceId, item.GetProperty("startsAt").GetDateTimeOffset()));
                }
            }

            if (!json.RootElement.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }
        }

        return all;
    }

    internal static async Task<List<JsonElement>> ReadMyReservationsAsync(HttpClient client, string token, string section)
    {
        using var response = await GetRawAsync(client, token, $"{MyReservationsPath}?section={section}&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    internal static async Task<List<JsonElement>> ReadMyMatchesAsync(HttpClient client, string token, string section)
    {
        using var response = await GetRawAsync(client, token, $"{MyMatchesPath}?section={section}&pageSize=50");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToList();
    }
}
