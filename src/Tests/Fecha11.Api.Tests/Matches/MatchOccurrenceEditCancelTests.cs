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
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;
using static Fecha11.Api.Tests.Matches.MatchSeriesTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationConcurrencyTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0014 (fatias 1 e 2 do plano): edição e cancelamento de <b>uma</b>
/// ocorrência (<c>PATCH /matches/{id}/occurrences/{occId}</c> e
/// <c>POST /matches/{id}/occurrences/{occId}/cancel</c>) contra Postgres real.
/// O teste central é o "vazamento zero": antes e depois da operação comparam-se
/// <b>todas as colunas</b> de <c>Matches</c>, <c>MatchLocations</c> (com
/// coordenadas, em WKB) e de todas as linhas de <c>MatchOccurrences</c> e
/// <c>MatchReservations</c> da partida (via <c>row_to_json</c>), e só a
/// ocorrência alvo pode mudar, e só nos campos esperados.
/// </summary>
public sealed class MatchOccurrenceEditCancelTests
{
    private const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    private const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    private const string MatchCancelledType = "https://fecha11.app/errors/match-cancelled";
    private const string OccurrenceCancelledType = "https://fecha11.app/errors/occurrence-cancelled";
    private const string AlreadyStartedType = "https://fecha11.app/errors/occurrence-already-started";
    private const string CapacityBelowConfirmedType = "https://fecha11.app/errors/capacity-below-confirmed";
    private const string MatchFrozenType = "https://fecha11.app/errors/match-frozen";
    private const int SeriesSize = 4;

    private static readonly string[] EditedColumns = ["StartsAt", "EndsAt", "TotalCapacity", "MinimumPlayers"];

    /// <summary>Estado bruto da partida em banco: linhas inteiras (todas as colunas), em texto JSON.</summary>
    private sealed record Snapshot(string Match, string Location, string Occurrences, string Reservations);

    // ---------------------------------------------------------------------
    // PATCH de uma ocorrência
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Editing_second_occurrence_changes_only_that_occurrence_with_zero_leak_to_siblings_match_location_or_reservations()
    {
        var email = UniqueEmail("occ-edit-iso");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);

            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(series.MatchId, target.Id),
                OccurrenceBody(target.StartsAt.AddHours(3), totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt.AddHours(3)),
                token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            {
                Assert.Equal(target.Id, json.RootElement.GetProperty("occurrence").GetProperty("occurrenceId").GetGuid());
                Assert.Equal(12, json.RootElement.GetProperty("occurrence").GetProperty("totalCapacity").GetInt32());
            }

            var after = await SnapshotAsync(factory, series.MatchId);
            Assert.Equal(before.Match, after.Match);
            Assert.Equal(before.Location, after.Location);
            Assert.Equal(before.Reservations, after.Reservations);

            var changes = ChangedColumns(before.Occurrences, after.Occurrences);
            Assert.Equal(SeriesSize, changes.Count);
            foreach (var occ in series.Occurrences)
            {
                if (occ.Id == target.Id)
                {
                    Assert.Equal(EditedColumns.OrderBy(c => c), changes[occ.Id].OrderBy(c => c));
                }
                else
                {
                    Assert.Empty(changes[occ.Id]);
                }
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("past", "StartsAt")]
    [InlineData("endsBeforeStart", "EndsAt")]
    [InlineData("capacityZero", "TotalCapacity")]
    [InlineData("capacityAbove", "TotalCapacity")]
    [InlineData("minAboveCapacity", "MinimumPlayers")]
    [InlineData("yearAboveSupported", "StartsAt")]
    public async Task Invalid_occurrence_fields_return_400_naming_the_field_and_change_nothing(string caseId, string field)
    {
        var email = UniqueEmail("occ-edit-400");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = caseId switch
            {
                "past" => OccurrenceBody(DateTimeOffset.UtcNow.AddDays(-1)),
                "endsBeforeStart" => OccurrenceBody(target.StartsAt, endsAt: target.StartsAt),
                "capacityZero" => OccurrenceBody(target.StartsAt, totalCapacity: 0, minimumPlayers: 1),
                "capacityAbove" => OccurrenceBody(target.StartsAt, totalCapacity: 1001),
                "minAboveCapacity" => OccurrenceBody(target.StartsAt, totalCapacity: 10, minimumPlayers: 11),
                "yearAboveSupported" => OccurrenceBody(new DateTimeOffset(9991, 1, 1, 20, 0, 0, TimeSpan.Zero)),
                _ => throw new InvalidOperationException(caseId),
            };

            using var response = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertErrorForField(problem.RootElement, field);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Unknown_match_unknown_occurrence_or_occurrence_of_another_match_return_404_and_change_nothing()
    {
        var email = UniqueEmail("occ-edit-404");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var other = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: 2));
            var target = series.Occurrences[1];
            var body = OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt);
            var before = await SnapshotAsync(factory, series.MatchId);

            using (var unknownMatch = await SendAsync(client, HttpMethod.Patch, OccurrencePath(Guid.NewGuid(), target.Id), body, token))
            {
                await AssertProblemAsync(unknownMatch, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var unknownOccurrence = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, Guid.NewGuid()), body, token))
            {
                await AssertProblemAsync(unknownOccurrence, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var foreignOccurrence = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, other.Occurrences[0].Id), body, token))
            {
                await AssertProblemAsync(foreignOccurrence, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_by_non_organizer_returns_403_and_changes_nothing()
    {
        var organizerEmail = UniqueEmail("occ-edit-own");
        var intruderEmail = UniqueEmail("occ-edit-intr");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var intruder = await CreateActorAsync(factory, client, intruderEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);

            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(series.MatchId, target.Id),
                OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt),
                intruder.Token);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, NotOrganizerType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, intruderEmail);
        }
    }

    [Fact]
    public async Task Edit_without_token_returns_401_and_unverified_user_gets_403_email_not_verified()
    {
        var email = UniqueEmail("occ-edit-auth");
        var unverifiedEmail = UniqueEmail("occ-edit-unver");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var body = OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt);
            var before = await SnapshotAsync(factory, series.MatchId);

            using (var anonymous = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            }

            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            using (var unverified = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, unverifiedToken))
            {
                await AssertProblemAsync(unverified, HttpStatusCode.Forbidden, EmailNotVerifiedType);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    [Fact]
    public async Task Edit_of_occurrence_in_cancelled_single_match_returns_409_match_cancelled()
    {
        var email = UniqueEmail("occ-edit-mc");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));
            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{single.MatchId}/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var before = await SnapshotAsync(factory, single.MatchId);
            var target = single.Occurrences[0];
            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(single.MatchId, target.Id),
                OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt),
                token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchCancelledType);
            Assert.Equal(before, await SnapshotAsync(factory, single.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_of_cancelled_occurrence_returns_409_occurrence_cancelled()
    {
        var email = UniqueEmail("occ-edit-oc");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            using (var cancel = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(series.MatchId, target.Id),
                OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 4, endsAt: target.EndsAt),
                token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, OccurrenceCancelledType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_of_occurrence_already_started_returns_409_occurrence_already_started()
    {
        var email = UniqueEmail("occ-edit-started");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];

            // Move a data para o passado direto no banco (a criação não aceita datas passadas).
            await SetStartsAtAsync(factory, target.Id, DateTimeOffset.UtcNow.AddHours(-1));
            var before = await SnapshotAsync(factory, series.MatchId);

            // Corpo com data futura válida, mas a ocorrência alvo já começou: o 409 vem sob a trava.
            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(series.MatchId, target.Id),
                OccurrenceBody(DateTimeOffset.UtcNow.AddDays(10), totalCapacity: 12, minimumPlayers: 4),
                token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, AlreadyStartedType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Capacity_below_confirmed_returns_409_capacity_below_confirmed()
    {
        var email = UniqueEmail("occ-edit-capbelow");
        var playerEmail = UniqueEmail("occ-edit-capbelow-p");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, email);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];

            var (status, _, reservationStatus, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("Confirmed", reservationStatus);

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(series.MatchId, target.Id),
                OccurrenceBody(target.StartsAt, totalCapacity: 1, minimumPlayers: 1, endsAt: target.EndsAt),
                organizer.Token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, CapacityBelowConfirmedType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Third_party_confirmed_freezes_startsAt_endsAt_and_minimumPlayers_with_match_frozen()
    {
        var email = UniqueEmail("occ-edit-frozen");
        var playerEmail = UniqueEmail("occ-edit-frozen-p");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, email);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];
            var (status, _, _, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);

            var before = await SnapshotAsync(factory, series.MatchId);
            var attempts = new[]
            {
                OccurrenceBody(target.StartsAt.AddHours(1), 10, 6, endsAt: target.EndsAt.AddHours(1)),
                OccurrenceBody(target.StartsAt, 10, 6, endsAt: target.EndsAt.AddMinutes(30)),
                OccurrenceBody(target.StartsAt, 10, 4, endsAt: target.EndsAt),
            };

            foreach (var body in attempts)
            {
                using var response = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, organizer.Token);
                await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchFrozenType);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task With_third_party_confirmed_only_totalCapacity_changes_and_resending_the_same_body_is_not_frozen()
    {
        var email = UniqueEmail("occ-edit-cap-ok");
        var playerEmail = UniqueEmail("occ-edit-cap-ok-p");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, email);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];
            var (status, _, _, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);

            var before = await SnapshotAsync(factory, series.MatchId);
            var body = OccurrenceBody(target.StartsAt, totalCapacity: 12, minimumPlayers: 6, endsAt: target.EndsAt);

            using (var first = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, organizer.Token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var afterFirst = await SnapshotAsync(factory, series.MatchId);
            var changes = ChangedColumns(before.Occurrences, afterFirst.Occurrences);
            Assert.Equal(new[] { "TotalCapacity" }, changes[target.Id]);
            Assert.Equal(before.Match, afterFirst.Match);
            Assert.Equal(before.Reservations, afterFirst.Reservations);

            // Mesmo corpo de novo: nada muda de fato para a ocorrência, então não é match-frozen.
            using var second = await SendAsync(client, HttpMethod.Patch, OccurrencePath(series.MatchId, target.Id), body, organizer.Token);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(afterFirst, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Single_match_accepts_the_occurrence_route_and_only_touches_its_occurrence()
    {
        var email = UniqueEmail("occ-edit-single");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));
            var target = single.Occurrences[0];
            var before = await SnapshotAsync(factory, single.MatchId);

            using var response = await SendAsync(
                client,
                HttpMethod.Patch,
                OccurrencePath(single.MatchId, target.Id),
                OccurrenceBody(target.StartsAt, totalCapacity: 8, minimumPlayers: 4, endsAt: target.EndsAt),
                token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var after = await SnapshotAsync(factory, single.MatchId);
            Assert.Equal(before.Match, after.Match);
            Assert.Equal(before.Location, after.Location);
            var changes = ChangedColumns(before.Occurrences, after.Occurrences);
            Assert.Equal(new[] { "TotalCapacity", "MinimumPlayers" }.OrderBy(c => c), changes[target.Id].OrderBy(c => c));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // POST de cancelamento de uma ocorrência
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Cancelling_one_date_changes_only_that_occurrence_and_siblings_and_match_stay_active()
    {
        var email = UniqueEmail("occ-cancel-iso");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);

            using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            {
                Assert.Equal("Active", json.RootElement.GetProperty("matchStatus").GetString());
                Assert.Equal("Cancelled", json.RootElement.GetProperty("occurrenceStatus").GetString());
                Assert.Equal(target.Id, json.RootElement.GetProperty("occurrenceId").GetGuid());
            }

            var after = await SnapshotAsync(factory, series.MatchId);
            Assert.Equal(before.Match, after.Match);
            Assert.Equal(before.Location, after.Location);
            Assert.Equal(before.Reservations, after.Reservations);

            var changes = ChangedColumns(before.Occurrences, after.Occurrences);
            foreach (var occ in series.Occurrences)
            {
                Assert.Equal(occ.Id == target.Id ? new[] { "Status" } : Array.Empty<string>(), changes[occ.Id]);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelling_the_last_active_future_date_with_no_realized_dates_cancels_the_match()
    {
        var email = UniqueEmail("occ-cancel-last");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            for (var i = 0; i < SeriesSize; i++)
            {
                using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, series.Occurrences[i].Id) + "/cancel", null, token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var expected = i == SeriesSize - 1 ? "Cancelled" : "Active";
                Assert.Equal(expected, json.RootElement.GetProperty("matchStatus").GetString());
            }

            Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Realized_past_date_that_stays_active_keeps_the_match_active_until_it_is_cancelled_too()
    {
        var email = UniqueEmail("occ-cancel-past");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            // Data já realizada que segue Active (regra P-5: "todas Cancelled").
            await SetStartsAtAsync(factory, series.Occurrences[0].Id, DateTimeOffset.UtcNow.AddDays(-2));

            for (var i = 1; i < SeriesSize; i++)
            {
                using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, series.Occurrences[i].Id) + "/cancel", null, token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(MatchStatus.Active, await ReadMatchStatusAsync(factory, series.MatchId));

            using (var last = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, series.Occurrences[0].Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, last.StatusCode);
            }

            Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelling_occurrence_of_single_match_cancels_match_and_occurrence_as_before()
    {
        var email = UniqueEmail("occ-cancel-single");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var single = await CreateSeriesAsync(client, token, SeriesBody("Single"));

            using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(single.MatchId, single.Occurrences[0].Id) + "/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using (var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
            {
                Assert.Equal("Cancelled", json.RootElement.GetProperty("matchStatus").GetString());
                Assert.Equal("Cancelled", json.RootElement.GetProperty("occurrenceStatus").GetString());
            }

            Assert.Equal(MatchStatus.Cancelled, await ReadMatchStatusAsync(factory, single.MatchId));
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, single.Occurrences[0].Id));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelling_an_occurrence_twice_is_idempotent_and_keeps_siblings_active()
    {
        var email = UniqueEmail("occ-cancel-idem");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[2];

            using (var first = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using (var second = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
                using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
                Assert.Equal("Cancelled", json.RootElement.GetProperty("occurrenceStatus").GetString());
                Assert.Equal("Active", json.RootElement.GetProperty("matchStatus").GetString());
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
            Assert.Equal(MatchStatus.Active, await ReadMatchStatusAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelling_an_occurrence_that_already_started_is_allowed()
    {
        var email = UniqueEmail("occ-cancel-started");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var target = series.Occurrences[1];
            await SetStartsAtAsync(factory, target.Id, DateTimeOffset.UtcNow.AddHours(-1));

            using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, await ReadOccurrenceStatusAsync(factory, target.Id));
            Assert.Equal(MatchStatus.Active, await ReadMatchStatusAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelling_a_date_keeps_pending_and_confirmed_reservations_and_confirmed_count_intact()
    {
        var email = UniqueEmail("occ-cancel-res");
        var playerEmail = UniqueEmail("occ-cancel-res-p");
        var pendingEmail = UniqueEmail("occ-cancel-res-w");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, email);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var waiting = await CreateActorAsync(factory, client, pendingEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[1];

            var (status, _, reservationStatus, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("Confirmed", reservationStatus);
            await AddReservationAsync(factory, target.Id, waiting.UserId, MatchReservationStatus.Pending);

            var before = await ReadStateAsync(factory, target.Id);
            using var response = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, organizer.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var after = await AssertInvariantAsync(factory, target.Id);
            Assert.Equal(before.ConfirmedCount, after.ConfirmedCount);
            Assert.Equal(before.Statuses.OrderBy(s => s), after.Statuses.OrderBy(s => s));
            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, target.Id, player.UserId)));
            Assert.Equal(MatchReservationStatus.Pending, Assert.Single(await ReadUserStatusesAsync(factory, target.Id, waiting.UserId)));
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, pendingEmail);
        }
    }

    [Fact]
    public async Task Cancel_of_occurrence_returns_404_for_unknown_or_foreign_ids_and_403_for_non_organizer_and_401_without_token()
    {
        var organizerEmail = UniqueEmail("occ-cancel-404");
        var intruderEmail = UniqueEmail("occ-cancel-intr");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var intruder = await CreateActorAsync(factory, client, intruderEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
            var other = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: 2));
            var target = series.Occurrences[1];
            var before = await SnapshotAsync(factory, series.MatchId);

            using (var unknownMatch = await SendAsync(client, HttpMethod.Post, OccurrencePath(Guid.NewGuid(), target.Id) + "/cancel", null, organizer.Token))
            {
                await AssertProblemAsync(unknownMatch, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var unknownOccurrence = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, Guid.NewGuid()) + "/cancel", null, organizer.Token))
            {
                await AssertProblemAsync(unknownOccurrence, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var foreign = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, other.Occurrences[0].Id) + "/cancel", null, organizer.Token))
            {
                await AssertProblemAsync(foreign, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var byOther = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, intruder.Token))
            {
                await AssertProblemAsync(byOther, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            using (var anonymous = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, target.Id) + "/cancel", null, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, intruderEmail);
        }
    }

    [Fact]
    public async Task After_cancelling_one_active_series_date_every_read_reflects_it_and_other_dates_stay_reservable()
    {
        var email = UniqueEmail("occ-cancel-reads");
        var playerEmail = UniqueEmail("occ-cancel-reads-p");
        var lateEmail = UniqueEmail("occ-cancel-reads-q");
        // Localização própria para a listagem por raio enxergar só esta série (como em MatchSeriesTests).
        var geocoder = new StubAddressGeocoder(_ => new GeocodingResult(Latitude: -20.4321, Longitude: -40.1234));
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, email);
            var player = await CreateActorAsync(factory, client, playerEmail);
            var late = await CreateActorAsync(factory, client, lateEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var cancelled = series.Occurrences[1];
            var other = series.Occurrences[2];

            var (status, _, _, _) = await ReserveAsync(client, series.MatchId, cancelled.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);

            using (var cancel = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, cancelled.Id) + "/cancel", null, organizer.Token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            // Listagem: a data cancelada some; as outras datas da série continuam.
            var listed = await ReadListingForSeriesAsync(client, player.Token, "Recent", series.MatchId);
            Assert.DoesNotContain(listed, item => item.OccurrenceId == cancelled.Id);
            Assert.Contains(listed, item => item.OccurrenceId == other.Id);

            // /me/matches do organizador: a data cancelada sai da Active e vai para Past.
            var organizerActive = await ReadMyMatchesAsync(client, organizer.Token, "Active");
            Assert.DoesNotContain(organizerActive, item => item.GetProperty("occurrenceId").GetGuid() == cancelled.Id);
            var organizerPast = await ReadMyMatchesAsync(client, organizer.Token, "Past");
            Assert.Contains(organizerPast, item => item.GetProperty("occurrenceId").GetGuid() == cancelled.Id);

            // /me/reservations do participante: reserva na data cancelada vira Cancelled/MatchCancelled.
            var cancelledSection = await ReadMyReservationsAsync(client, player.Token, "Cancelled");
            var entry = Assert.Single(cancelledSection, item => item.GetProperty("occurrenceId").GetGuid() == cancelled.Id);
            Assert.Equal("MatchCancelled", entry.GetProperty("reason").GetString());
            var confirmedSection = await ReadMyReservationsAsync(client, player.Token, "Confirmed");
            Assert.DoesNotContain(confirmedSection, item => item.GetProperty("occurrenceId").GetGuid() == cancelled.Id);

            // Detalhes da data cancelada: 200 com occurrenceStatus Cancelled.
            var details = await GetDetailsJsonAsync(client, player.Token, series.MatchId, $"occurrenceId={cancelled.Id}");
            Assert.Equal("Cancelled", details.GetProperty("occurrenceStatus").GetString());

            // Quero jogar na data cancelada: 409 occurrence-closed (quem nunca reservou).
            var (closedStatus, closedType, _, _) = await ReserveAsync(client, series.MatchId, cancelled.Id, late.Token);
            Assert.Equal(HttpStatusCode.Conflict, closedStatus);
            Assert.Equal(OccurrenceClosedType, closedType);

            // As outras datas seguem reserváveis.
            var (otherStatus, _, otherReservation, _) = await ReserveAsync(client, series.MatchId, other.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, otherStatus);
            Assert.Equal("Confirmed", otherReservation);
        }
        finally
        {
            await CleanupAsync(factory, email);
            await CleanupAsync(factory, playerEmail);
            await CleanupAsync(factory, lateEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static string OccurrencePath(Guid matchId, Guid occurrenceId) => $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}";

    private static Dictionary<string, object?> OccurrenceBody(
        DateTimeOffset startsAt,
        int totalCapacity = 10,
        int minimumPlayers = 6,
        DateTimeOffset? endsAt = null) => new()
        {
            ["startsAt"] = startsAt,
            ["endsAt"] = endsAt ?? startsAt.AddHours(2),
            ["totalCapacity"] = totalCapacity,
            ["minimumPlayers"] = minimumPlayers,
        };

    /// <summary>Série de 4 com aprovação automática (reserva livre vira Confirmed na hora).</summary>
    private static Dictionary<string, object?> AutomaticSeriesBody()
    {
        var body = SeriesBody("Weekly", count: SeriesSize);
        body["approvalMode"] = "Automatic";
        return body;
    }

    private static async Task<Snapshot> SnapshotAsync(MatchTestFactory factory, Guid matchId)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString(factory));
        await connection.OpenAsync();
        return new Snapshot(
            await ScalarTextAsync(connection, "SELECT row_to_json(m)::text FROM \"Matches\" m WHERE m.\"Id\" = @id", matchId),
            await ScalarTextAsync(connection, "SELECT row_to_json(l)::text FROM \"MatchLocations\" l WHERE l.\"Id\" = @id", matchId),
            await ScalarTextAsync(
                connection,
                "SELECT COALESCE(json_agg(o ORDER BY o.\"Id\")::text, '[]') FROM \"MatchOccurrences\" o WHERE o.\"MatchId\" = @id",
                matchId),
            await ScalarTextAsync(
                connection,
                "SELECT COALESCE(json_agg(r ORDER BY r.\"Id\")::text, '[]') FROM \"MatchReservations\" r " +
                "WHERE r.\"OccurrenceId\" IN (SELECT o.\"Id\" FROM \"MatchOccurrences\" o WHERE o.\"MatchId\" = @id)",
                matchId));
    }

    private static async Task<string> ScalarTextAsync(NpgsqlConnection connection, string sql, Guid id)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        return (string?)await command.ExecuteScalarAsync() ?? string.Empty;
    }

    /// <summary>Por ocorrência (pelo Id), os nomes das colunas cujo valor bruto mudou entre dois snapshots.</summary>
    private static Dictionary<Guid, string[]> ChangedColumns(string before, string after)
    {
        using var beforeJson = JsonDocument.Parse(before);
        using var afterJson = JsonDocument.Parse(after);
        Assert.Equal(beforeJson.RootElement.GetArrayLength(), afterJson.RootElement.GetArrayLength());

        var result = new Dictionary<Guid, string[]>();
        foreach (var row in beforeJson.RootElement.EnumerateArray())
        {
            var id = row.GetProperty("Id").GetGuid();
            var counterpart = afterJson.RootElement.EnumerateArray()
                .Single(candidate => candidate.GetProperty("Id").GetGuid() == id);
            result[id] = row.EnumerateObject()
                .Where(property => property.Value.GetRawText() != counterpart.GetProperty(property.Name).GetRawText())
                .Select(property => property.Name)
                .ToArray();
        }

        return result;
    }

    private static async Task<MatchStatus> ReadMatchStatusAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.Status).SingleAsync();
    }

    private static async Task<MatchOccurrenceStatus> ReadOccurrenceStatusAsync(MatchTestFactory factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking().Where(o => o.Id == occurrenceId).Select(o => o.Status).SingleAsync();
    }
}
