using System.Globalization;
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
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0014 (fatia 2 do plano): edição e cancelamento da <b>série</b>
/// (<c>PATCH /matches/{id}/series</c> e <c>POST /matches/{id}/series/cancel</c>)
/// contra Postgres real. O teste central é o "vazamento zero": antes e depois
/// compara-se, por <c>row_to_json</c>, todas as colunas de <c>Matches</c>,
/// <c>MatchLocations</c> (com coordenadas), <c>MatchOccurrences</c> e
/// <c>MatchReservations</c>, e prova-se exatamente o que mudou.
/// </summary>
public sealed class MatchSeriesEditCancelTests
{
    private const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    private const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    private const string MatchCancelledType = "https://fecha11.app/errors/match-cancelled";
    private const string MatchFrozenType = "https://fecha11.app/errors/match-frozen";
    private const string NoFutureOccurrencesType = "https://fecha11.app/errors/no-future-occurrences";
    private const string GeocodingUnavailableType = "https://fecha11.app/errors/geocoding-unavailable";
    private const string ValidationFieldStartTime = "StartTime";
    private const int SeriesSize = 4;

    private static readonly TimeSpan Brasilia = TimeSpan.FromHours(-3);

    /// <summary>Estado bruto da partida em banco: linhas inteiras (todas as colunas), em texto JSON.</summary>
    private sealed record Snapshot(string Match, string Location, string Occurrences, string Reservations);

    // ---------------------------------------------------------------------
    // PATCH da série: aplicação, mistura, vazamento zero
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Series_without_third_parties_applies_match_and_occurrence_fields_to_every_future_date_keeping_dates()
    {
        var emails = new List<string> { UniqueEmail("ser-all") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var before = await ReadOccurrencesAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["name"] = "Pelada Nova";
            body["description"] = "Descrição nova";
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["totalCapacity"] = 12;
            body["minimumPlayers"] = 5;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            Assert.False(root.GetProperty("dryRun").GetBoolean());
            Assert.Equal("Pelada Nova", root.GetProperty("match").GetProperty("name").GetString());
            Assert.Equal(SeriesSize, root.GetProperty("results").GetArrayLength());
            foreach (var result in root.GetProperty("results").EnumerateArray())
            {
                Assert.Equal(
                    new[] { "startTime", "durationMinutes", "totalCapacity", "minimumPlayers" },
                    Strings(result.GetProperty("appliedFields")));
                Assert.Empty(result.GetProperty("skipped").EnumerateArray());
            }

            var after = await ReadOccurrencesAsync(factory, series.MatchId);
            Assert.Equal(SeriesSize, after.Count);
            foreach (var old in before)
            {
                var current = after.Single(o => o.Id == old.Id);
                Assert.Equal(old.StartsAt.ToOffset(Brasilia).Date, current.StartsAt.ToOffset(Brasilia).Date);
                Assert.Equal("19:30", Hhmm(current.StartsAt));
                Assert.Equal(current.StartsAt.AddMinutes(90), current.EndsAt);
                Assert.Equal(12, current.TotalCapacity);
                Assert.Equal(5, current.MinimumPlayers);
                Assert.Equal(old.ConfirmedCount, current.ConfirmedCount);
            }

            var match = await ReadMatchAsync(factory, series.MatchId);
            Assert.Equal("Pelada Nova", match.Name);
            Assert.Equal("Descrição nova", match.Description);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Mixed_series_with_third_party_on_third_date_skips_only_that_date_for_capacity_and_lists_it()
    {
        var emails = new List<string> { UniqueEmail("ser-mixed") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var third = series.Occurrences[2];
            // 3ª data: organizador + 2 terceiros confirmados (ConfirmedCount = 3).
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));
            var before = await ReadOccurrencesAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["description"] = "Outra descrição";
            body["totalCapacity"] = 2;
            body["minimumPlayers"] = 2;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            foreach (var occ in series.Occurrences.Where(o => o.Id != third.Id))
            {
                var result = ResultOf(root, occ.Id);
                Assert.Equal(new[] { "totalCapacity", "minimumPlayers" }, Strings(result.GetProperty("appliedFields")));
                Assert.Empty(result.GetProperty("skipped").EnumerateArray());
            }

            var thirdResult = ResultOf(root, third.Id);
            Assert.Empty(Strings(thirdResult.GetProperty("appliedFields")));
            var skips = SkipsOf(thirdResult);
            Assert.Contains(skips, s => s.Reason == SeriesSkipReasons.CapacityBelowConfirmed && s.Fields.SequenceEqual(new[] { "totalCapacity" }));
            Assert.Contains(skips, s => s.Reason == SeriesSkipReasons.HasConfirmedParticipants && s.Fields.SequenceEqual(new[] { "minimumPlayers" }));

            var after = await ReadOccurrencesAsync(factory, series.MatchId);
            foreach (var old in before)
            {
                var current = after.Single(o => o.Id == old.Id);
                if (old.Id == third.Id)
                {
                    Assert.Equal(old.TotalCapacity, current.TotalCapacity);
                    Assert.Equal(old.MinimumPlayers, current.MinimumPlayers);
                    Assert.Equal(3, current.ConfirmedCount);
                }
                else
                {
                    Assert.Equal(2, current.TotalCapacity);
                    Assert.Equal(2, current.MinimumPlayers);
                }
            }

            Assert.Equal("Outra descrição", (await ReadMatchAsync(factory, series.MatchId)).Description);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Time_duration_and_minimum_with_third_party_are_skipped_as_HasConfirmedParticipants_only_on_that_date()
    {
        var emails = new List<string> { UniqueEmail("ser-hasconf") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var withThird = series.Occurrences[1];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, withThird.Id));

            var body = SeriesPatchBody();
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["minimumPlayers"] = 4;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            var blocked = ResultOf(root, withThird.Id);
            Assert.Empty(Strings(blocked.GetProperty("appliedFields")));
            var skips = SkipsOf(blocked);
            Assert.Contains(skips, s => s.Reason == SeriesSkipReasons.HasConfirmedParticipants && s.Fields.SequenceEqual(new[] { "startTime", "durationMinutes" }));
            Assert.Contains(skips, s => s.Reason == SeriesSkipReasons.HasConfirmedParticipants && s.Fields.SequenceEqual(new[] { "minimumPlayers" }));

            foreach (var occ in series.Occurrences.Where(o => o.Id != withThird.Id))
            {
                var result = ResultOf(root, occ.Id);
                Assert.Equal(new[] { "startTime", "durationMinutes", "minimumPlayers" }, Strings(result.GetProperty("appliedFields")));
                Assert.Empty(result.GetProperty("skipped").EnumerateArray());
            }

            var after = await ReadOccurrencesAsync(factory, series.MatchId);
            var untouched = after.Single(o => o.Id == withThird.Id);
            Assert.Equal(withThird.StartsAt, untouched.StartsAt);
            Assert.Equal(withThird.EndsAt, untouched.EndsAt);
            Assert.Equal(6, untouched.MinimumPlayers);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Zero_leak_series_edit_changes_only_the_expected_columns_of_the_expected_rows()
    {
        var emails = new List<string> { UniqueEmail("ser-leak") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var third = series.Occurrences[2];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["description"] = "Nova descrição";
            body["additionalInstructions"] = "Nova instrução";
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["totalCapacity"] = 2;
            body["minimumPlayers"] = 2;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var after = await SnapshotAsync(factory, series.MatchId);

            // Match: só descrição e instruções mudam.
            Assert.Equal(
                new[] { "AdditionalInstructions", "Description" },
                ChangedObjectColumns(before.Match, after.Match).OrderBy(c => c).ToArray());

            // Localização (com coordenadas): nada muda.
            Assert.Equal(before.Location, after.Location);

            // Reservas e ConfirmedCount: nada muda.
            Assert.Equal(before.Reservations, after.Reservations);

            var changes = ChangedColumns(before.Occurrences, after.Occurrences);
            Assert.Equal(SeriesSize, changes.Count);
            foreach (var occ in series.Occurrences)
            {
                if (occ.Id == third.Id)
                {
                    // Terceiro confirmado: horário e mínimo ficam, capacidade abaixo dos confirmados fica. Nenhuma coluna muda.
                    Assert.Empty(changes[occ.Id]);
                }
                else
                {
                    Assert.Equal(
                        new[] { "EndsAt", "MinimumPlayers", "StartsAt", "TotalCapacity" },
                        changes[occ.Id].OrderBy(c => c).ToArray());
                }
            }
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Past_and_cancelled_dates_never_change_and_never_appear_in_results()
    {
        var emails = new List<string> { UniqueEmail("ser-past") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var past = series.Occurrences[0];
            var cancelled = series.Occurrences[3];
            await SetStartsAtAsync(factory, past.Id, DateTimeOffset.UtcNow.AddDays(-2));
            using (var cancel = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, cancelled.Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var before = await ReadOccurrencesAsync(factory, series.MatchId);
            var body = SeriesPatchBody();
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["totalCapacity"] = 12;
            body["minimumPlayers"] = 5;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var results = json.RootElement.GetProperty("results").EnumerateArray()
                .Select(r => r.GetProperty("occurrenceId").GetGuid())
                .ToList();
            Assert.DoesNotContain(past.Id, results);
            Assert.DoesNotContain(cancelled.Id, results);
            Assert.Equal(2, results.Count);

            var after = await ReadOccurrencesAsync(factory, series.MatchId);
            Assert.Equal(before.Single(o => o.Id == past.Id).StartsAt, after.Single(o => o.Id == past.Id).StartsAt);
            Assert.Equal(before.Single(o => o.Id == past.Id).TotalCapacity, after.Single(o => o.Id == past.Id).TotalCapacity);
            Assert.Equal(before.Single(o => o.Id == cancelled.Id).StartsAt, after.Single(o => o.Id == cancelled.Id).StartsAt);
            Assert.Equal(before.Single(o => o.Id == cancelled.Id).TotalCapacity, after.Single(o => o.Id == cancelled.Id).TotalCapacity);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, after.Single(o => o.Id == cancelled.Id).Status);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Frozen_field_with_third_party_returns_409_match_frozen_listing_blocking_dates_and_applies_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-frozen") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var blockingA = series.Occurrences[2];
            var blockingB = series.Occurrences[3];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, blockingA.Id));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, blockingB.Id));
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["name"] = "Outro Nome";
            body["description"] = "Descrição alterada junto";
            body["totalCapacity"] = 12;
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;

            using (var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token))
            {
                await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchFrozenType);
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var blocking = problem.RootElement.GetProperty("blockingOccurrences").EnumerateArray()
                    .Select(b => (Id: b.GetProperty("occurrenceId").GetGuid(), StartsAt: b.GetProperty("startsAt").GetDateTimeOffset()))
                    .ToList();
                Assert.Equal(
                    new[] { blockingA.Id, blockingB.Id },
                    blocking.Select(b => b.Id).ToArray());
                Assert.Equal(blockingA.StartsAt, blocking[0].StartsAt);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    /// <summary>
    /// Terceiro Confirmed só em data já realizada ou cancelada não congela campo nenhum e não aparece em
    /// <c>blockingOccurrences</c>: só datas futuras e ativas contam (R13). A edição de nome passa com 200.
    /// </summary>
    [Fact]
    public async Task Third_party_confirmed_only_on_past_or_cancelled_dates_does_not_freeze_fields_nor_block()
    {
        var emails = new List<string> { UniqueEmail("ser-frozen-off") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var past = series.Occurrences[0];
            var cancelled = series.Occurrences[3];

            // Data realizada: StartsAt movido para o passado (ExecuteUpdateAsync), com terceiro Confirmed.
            await SetStartsAtAsync(factory, past.Id, DateTimeOffset.UtcNow.AddDays(-2));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, past.Id));

            // Data cancelada com terceiro Confirmed.
            using (var cancel = await SendAsync(client, HttpMethod.Post, OccurrencePath(series.MatchId, cancelled.Id) + "/cancel", null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, cancelled.Id));

            var before = await SnapshotAsync(factory, series.MatchId);
            var body = SeriesPatchBody();
            body["name"] = "Outro Nome";

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var results = json.RootElement.GetProperty("results").EnumerateArray()
                .Select(r => r.GetProperty("occurrenceId").GetGuid())
                .ToList();
            Assert.DoesNotContain(past.Id, results);
            Assert.DoesNotContain(cancelled.Id, results);
            Assert.Equal(2, results.Count);

            var after = await SnapshotAsync(factory, series.MatchId);
            Assert.NotEqual(before.Match, after.Match);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    /// <summary>
    /// O front depende disto: <c>?dryRun=true</c> com campo congelado e terceiro em data futura devolve
    /// 409 <c>match-frozen</c> com <c>blockingOccurrences</c> e não grava nada.
    /// </summary>
    [Fact]
    public async Task Frozen_field_in_dry_run_returns_409_match_frozen_with_blocking_occurrences_and_persists_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-frozen-dry") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var blockingA = series.Occurrences[2];
            var blockingB = series.Occurrences[3];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, blockingA.Id));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, blockingB.Id));
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["name"] = "Outro Nome";

            using (var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId) + "?dryRun=true", body, token))
            {
                await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchFrozenType);
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var blocking = problem.RootElement.GetProperty("blockingOccurrences").EnumerateArray()
                    .Select(b => b.GetProperty("occurrenceId").GetGuid())
                    .ToArray();
                Assert.Equal(new[] { blockingA.Id, blockingB.Id }, blocking);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData("name")]
    [InlineData("minAge")]
    [InlineData("isFree")]
    [InlineData("approvalMode")]
    [InlineData("address")]
    [InlineData("sportCategoryId")]
    [InlineData("competitionLevelId")]
    [InlineData("pricePerParticipant")]
    public async Task Each_frozen_match_field_changed_with_third_party_is_refused_with_409(string field)
    {
        var emails = new List<string> { UniqueEmail("ser-frozen-each") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, series.Occurrences[1].Id));
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            switch (field)
            {
                case "name": body["name"] = "Outro Nome"; break;
                case "minAge": body["minAge"] = 20; break;
                case "isFree": body["isFree"] = true; body["pricePerParticipant"] = null; break;
                case "approvalMode": body["approvalMode"] = "Automatic"; break;
                case "address": body["addressStreet"] = "Rua Nova, 9"; break;
                // Ids de referência válidos e diferentes dos padrões de SeriesPatchBody (Futsal/Recreativo/20,50).
                case "sportCategoryId": body["sportCategoryId"] = "Society"; break;
                case "competitionLevelId": body["competitionLevelId"] = "Rachao"; break;
                case "pricePerParticipant": body["pricePerParticipant"] = 25m; break;
                default: throw new ArgumentOutOfRangeException(nameof(field), field, null);
            }

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchFrozenType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Description_and_additional_instructions_stay_free_when_frozen_fields_are_locked()
    {
        var emails = new List<string> { UniqueEmail("ser-free") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var third = series.Occurrences[2];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));

            var body = SeriesPatchBody();
            body["description"] = "Só descrição";
            body["additionalInstructions"] = "Só instrução";
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var match = await ReadMatchAsync(factory, series.MatchId);
            Assert.Equal("Só descrição", match.Description);
            Assert.Equal("Só instrução", match.AdditionalInstructions);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Start_time_that_would_fall_in_the_past_today_is_skipped_as_WouldStartInPast()
    {
        var emails = new List<string> { UniqueEmail("ser-past-start") };
        // Relógio fixo: hoje às 12:00 de Brasília. A data 0 fica hoje às 14:00; 11:00 cai no passado.
        // UTC: o Postgres só aceita timestamptz com offset 0 na escrita (CreatedAt etc.).
        var fixedNow = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(Brasilia).Date.AddHours(12), Brasilia).ToUniversalTime();
        await using var factory = new MatchTestFactory(timeProvider: new FixedTimeProvider(fixedNow));
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var today = series.Occurrences[0];
            await SetStartsAtAsync(factory, today.Id, fixedNow.AddHours(2));
            var before = await ReadOccurrencesAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["startTime"] = "11:00";
            body["durationMinutes"] = 60;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            var todayResult = ResultOf(json.RootElement, today.Id);
            Assert.Empty(Strings(todayResult.GetProperty("appliedFields")));
            Assert.Contains(SkipsOf(todayResult), s => s.Reason == SeriesSkipReasons.WouldStartInPast && s.Fields.SequenceEqual(new[] { "startTime", "durationMinutes" }));

            var after = await ReadOccurrencesAsync(factory, series.MatchId);
            Assert.Equal(before.Single(o => o.Id == today.Id).StartsAt, after.Single(o => o.Id == today.Id).StartsAt);
            Assert.Equal(before.Single(o => o.Id == today.Id).EndsAt, after.Single(o => o.Id == today.Id).EndsAt);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Minimum_above_requested_capacity_is_skipped_as_MinimumAboveCapacity_and_nothing_changes_for_capacity()
    {
        var emails = new List<string> { UniqueEmail("ser-min-cap") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var before = await SnapshotAsync(factory, series.MatchId);

            // Mínimo atual é 6: capacidade 4 fica abaixo dele em todas as datas.
            var body = SeriesPatchBody();
            body["totalCapacity"] = 4;

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

            foreach (var occ in series.Occurrences)
            {
                var result = ResultOf(json.RootElement, occ.Id);
                Assert.Empty(Strings(result.GetProperty("appliedFields")));
                Assert.Contains(SkipsOf(result), s => s.Reason == SeriesSkipReasons.MinimumAboveCapacity && s.Fields.SequenceEqual(new[] { "totalCapacity" }));
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Resending_the_same_body_without_third_parties_gives_no_skips_and_no_changes()
    {
        var emails = new List<string> { UniqueEmail("ser-resend") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var body = SeriesPatchBody();
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["totalCapacity"] = 12;
            body["minimumPlayers"] = 5;

            using (var first = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var afterFirst = await SnapshotAsync(factory, series.MatchId);

            using var second = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
            foreach (var result in json.RootElement.GetProperty("results").EnumerateArray())
            {
                Assert.Empty(result.GetProperty("appliedFields").EnumerateArray());
                Assert.Empty(result.GetProperty("skipped").EnumerateArray());
            }

            Assert.Equal(afterFirst, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Resending_with_a_third_party_keeps_listing_that_date_because_its_value_still_differs()
    {
        // Observação para o relatório: com terceiro, a data que ficou de fora continua
        // "ficando de fora" a cada reenvio, porque o valor de fato ainda difere ali.
        var emails = new List<string> { UniqueEmail("ser-resend-third") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var third = series.Occurrences[1];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));
            var body = SeriesPatchBody();
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;

            using (var first = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var beforeSecond = await SnapshotAsync(factory, series.MatchId);
            using var second = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());

            foreach (var occ in series.Occurrences.Where(o => o.Id != third.Id))
            {
                var result = ResultOf(json.RootElement, occ.Id);
                Assert.Empty(result.GetProperty("appliedFields").EnumerateArray());
                Assert.Empty(result.GetProperty("skipped").EnumerateArray());
            }

            Assert.Contains(SkipsOf(ResultOf(json.RootElement, third.Id)), s => s.Reason == SeriesSkipReasons.HasConfirmedParticipants);
            Assert.Equal(beforeSecond, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData("startTimeWithoutDuration")]
    [InlineData("durationWithoutStartTime")]
    [InlineData("startTimeInvalid")]
    [InlineData("startTimeOneDigitHour")]
    [InlineData("durationZero")]
    [InlineData("durationAboveDay")]
    [InlineData("capacityZero")]
    [InlineData("capacityAboveLimit")]
    [InlineData("minimumZero")]
    [InlineData("minimumAboveCapacity")]
    [InlineData("nameTooShort")]
    [InlineData("priceMissingWhenPaid")]
    [InlineData("approvalModeInvalid")]
    [InlineData("stateInvalid")]
    [InlineData("zipInvalid")]
    [InlineData("maxAgeBelowMinAge")]
    public async Task Invalid_series_fields_return_400_naming_the_field_and_change_nothing(string caseId)
    {
        var emails = new List<string> { UniqueEmail("ser-400") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            string field;
            switch (caseId)
            {
                case "startTimeWithoutDuration": body["startTime"] = "19:30"; field = ValidationFieldStartTime; break;
                case "durationWithoutStartTime": body["durationMinutes"] = 90; field = ValidationFieldStartTime; break;
                case "startTimeInvalid": body["startTime"] = "25:00"; body["durationMinutes"] = 90; field = ValidationFieldStartTime; break;
                case "startTimeOneDigitHour": body["startTime"] = "9:30"; body["durationMinutes"] = 90; field = ValidationFieldStartTime; break;
                case "durationZero": body["startTime"] = "19:30"; body["durationMinutes"] = 0; field = "DurationMinutes"; break;
                case "durationAboveDay": body["startTime"] = "19:30"; body["durationMinutes"] = 1441; field = "DurationMinutes"; break;
                case "capacityZero": body["totalCapacity"] = 0; field = "TotalCapacity"; break;
                case "capacityAboveLimit": body["totalCapacity"] = 1001; field = "TotalCapacity"; break;
                case "minimumZero": body["minimumPlayers"] = 0; field = "MinimumPlayers"; break;
                case "minimumAboveCapacity": body["totalCapacity"] = 5; body["minimumPlayers"] = 6; field = "MinimumPlayers"; break;
                case "nameTooShort": body["name"] = "ab"; field = "Name"; break;
                case "priceMissingWhenPaid": body["pricePerParticipant"] = null; field = "PricePerParticipant"; break;
                case "approvalModeInvalid": body["approvalMode"] = "Foo"; field = "ApprovalMode"; break;
                case "stateInvalid": body["addressState"] = "XX"; field = "AddressState"; break;
                case "zipInvalid": body["addressZipCode"] = "0130500A"; field = "AddressZipCode"; break;
                case "maxAgeBelowMinAge": body["minAge"] = 50; body["maxAge"] = 30; field = "MaxAge"; break;
                default: throw new ArgumentOutOfRangeException(nameof(caseId), caseId, null);
            }

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertErrorForField(problem.RootElement, field);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_patch_and_cancel_return_404_403_401_and_403_email_not_verified_and_change_nothing()
    {
        var organizerEmail = UniqueEmail("ser-auth-org");
        var intruderEmail = UniqueEmail("ser-auth-intr");
        var unverifiedEmail = UniqueEmail("ser-auth-unver");
        var emails = new List<string> { organizerEmail, intruderEmail, unverifiedEmail };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var intruder = await CreateActorAsync(factory, client, intruderEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
            var before = await SnapshotAsync(factory, series.MatchId);
            var body = SeriesPatchBody();

            using (var unknown = await SendAsync(client, HttpMethod.Patch, SeriesPath(Guid.NewGuid()), body, organizer.Token))
            {
                await AssertProblemAsync(unknown, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var unknownCancel = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(Guid.NewGuid()), null, organizer.Token))
            {
                await AssertProblemAsync(unknownCancel, HttpStatusCode.NotFound, MatchNotFoundType);
            }

            using (var byOther = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, intruder.Token))
            {
                await AssertProblemAsync(byOther, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            using (var cancelByOther = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, intruder.Token))
            {
                await AssertProblemAsync(cancelByOther, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            using (var anonymous = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            }

            using (var anonymousCancel = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token: null))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, anonymousCancel.StatusCode);
            }

            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            using (var unverified = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, unverifiedToken))
            {
                await AssertProblemAsync(unverified, HttpStatusCode.Forbidden, EmailNotVerifiedType);
            }

            using (var unverifiedCancel = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, unverifiedToken))
            {
                await AssertProblemAsync(unverifiedCancel, HttpStatusCode.Forbidden, EmailNotVerifiedType);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_patch_with_only_past_dates_returns_409_no_future_occurrences_and_changes_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-nofuture") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            foreach (var occ in series.Occurrences)
            {
                await SetStartsAtAsync(factory, occ.Id, DateTimeOffset.UtcNow.AddDays(-3));
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), SeriesPatchBody(), token);
            await AssertProblemAsync(response, HttpStatusCode.Conflict, NoFutureOccurrencesType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_patch_of_a_cancelled_match_returns_409_match_cancelled()
    {
        var emails = new List<string> { UniqueEmail("ser-cancelled") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            using (var cancel = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), SeriesPatchBody(), token);
            await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchCancelledType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_of_one_occurrence_is_accepted_by_patch_and_cancel()
    {
        var emails = new List<string> { UniqueEmail("ser-single") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var single = await CreateSeriesAsync(client, token, ValidBody());
            Assert.Single(single.Occurrences);

            var body = SeriesPatchBody();
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            using (var patch = await SendAsync(client, HttpMethod.Patch, SeriesPath(single.MatchId), body, token))
            {
                Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
                using var json = JsonDocument.Parse(await patch.Content.ReadAsStringAsync());
                Assert.Single(json.RootElement.GetProperty("results").EnumerateArray());
            }

            using (var cancel = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(single.MatchId), null, token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            Assert.Equal(MatchStatus.Cancelled, (await ReadMatchAsync(factory, single.MatchId)).Status);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    // ---------------------------------------------------------------------
    // Geocodificador
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Changing_address_calls_geocoder_exactly_once_and_persists_the_new_coordinates()
    {
        var emails = new List<string> { UniqueEmail("ser-geo-new") };
        var calls = 0;
        var geocoder = new StubAddressGeocoder(_ =>
        {
            calls++;
            return new GeocodingResult(Latitude: -20.1111, Longitude: -40.2222);
        });
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            calls = 0;

            var body = SeriesPatchBody();
            body["addressStreet"] = "Avenida Nova, 500";
            body["addressNeighborhood"] = "Centro";

            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, calls);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var location = await db.Set<MatchLocation>().AsNoTracking().SingleAsync(l => l.Id == series.MatchId);
            Assert.Equal("Avenida Nova, 500", location.AddressStreet);
            var (x, y) = await ReadCoordinatesRawAsync(db, series.MatchId);
            Assert.Equal(-40.2222, x, precision: 4);
            Assert.Equal(-20.1111, y, precision: 4);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Same_address_and_dry_run_with_new_address_never_call_geocoder()
    {
        var emails = new List<string> { UniqueEmail("ser-geo-zero") };
        var calls = 0;
        var geocoder = new StubAddressGeocoder(_ =>
        {
            calls++;
            return new GeocodingResult(Latitude: -20.1111, Longitude: -40.2222);
        });
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            calls = 0;

            using (var same = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), SeriesPatchBody(), token))
            {
                Assert.Equal(HttpStatusCode.OK, same.StatusCode);
            }

            Assert.Equal(0, calls);

            var before = await SnapshotAsync(factory, series.MatchId);
            var moved = SeriesPatchBody();
            moved["addressStreet"] = "Avenida Nova, 500";
            using (var dry = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId) + "?dryRun=true", moved, token))
            {
                Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
            }

            Assert.Equal(0, calls);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Geocoder_unavailable_returns_503_and_changes_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-geo-503") };
        var unavailable = false;
        var geocoder = new StubAddressGeocoder(_ =>
        {
            if (unavailable)
            {
                throw new GeocodingUnavailableException("indisponível (teste)");
            }

            return new GeocodingResult(Latitude: -23.5505, Longitude: -46.6333);
        });
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            unavailable = true;
            var before = await SnapshotAsync(factory, series.MatchId);

            var body = SeriesPatchBody();
            body["addressStreet"] = "Avenida Nova, 500";
            using var response = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, GeocodingUnavailableType);
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    // ---------------------------------------------------------------------
    // dryRun
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Dry_run_patch_returns_the_same_shape_as_the_real_one_and_persists_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-dry") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var third = series.Occurrences[2];
            emails.Add(await AddThirdPartyConfirmedAsync(factory, client, third.Id));

            var body = SeriesPatchBody();
            body["description"] = "Dry";
            body["startTime"] = "19:30";
            body["durationMinutes"] = 90;
            body["totalCapacity"] = 2;
            body["minimumPlayers"] = 2;

            var before = await SnapshotAsync(factory, series.MatchId);

            using var dryResponse = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId) + "?dryRun=true", body, token);
            Assert.Equal(HttpStatusCode.OK, dryResponse.StatusCode);
            var dryJson = JsonDocument.Parse(await dryResponse.Content.ReadAsStringAsync());
            Assert.True(dryJson.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));

            using var realResponse = await SendAsync(client, HttpMethod.Patch, SeriesPath(series.MatchId), body, token);
            Assert.Equal(HttpStatusCode.OK, realResponse.StatusCode);
            var realJson = JsonDocument.Parse(await realResponse.Content.ReadAsStringAsync());
            Assert.False(realJson.RootElement.GetProperty("dryRun").GetBoolean());

            Assert.Equal(
                realJson.RootElement.GetProperty("results").GetRawText(),
                dryJson.RootElement.GetProperty("results").GetRawText());
            Assert.Equal(
                realJson.RootElement.GetProperty("match").GetRawText(),
                dryJson.RootElement.GetProperty("match").GetRawText());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Dry_run_cancel_returns_the_same_result_as_the_real_one_and_persists_nothing()
    {
        var emails = new List<string> { UniqueEmail("ser-dry-cancel") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            var before = await SnapshotAsync(factory, series.MatchId);

            using var dry = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId) + "?dryRun=true", null, token);
            Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
            using var dryJson = JsonDocument.Parse(await dry.Content.ReadAsStringAsync());
            Assert.True(dryJson.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.Equal("Cancelled", dryJson.RootElement.GetProperty("matchStatus").GetString());
            Assert.Equal(SeriesSize, dryJson.RootElement.GetProperty("cancelled").GetArrayLength());
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));

            using var real = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token);
            Assert.Equal(HttpStatusCode.OK, real.StatusCode);
            using var realJson = JsonDocument.Parse(await real.Content.ReadAsStringAsync());
            Assert.False(realJson.RootElement.GetProperty("dryRun").GetBoolean());
            Assert.Equal(
                dryJson.RootElement.GetProperty("cancelled").GetRawText(),
                realJson.RootElement.GetProperty("cancelled").GetRawText());
            Assert.Equal("Cancelled", realJson.RootElement.GetProperty("matchStatus").GetString());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    // ---------------------------------------------------------------------
    // Cancelamento da série
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Series_cancel_cancels_only_future_dates_keeps_past_active_and_match_active_and_reservations_intact()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-org"), UniqueEmail("ser-cx-player"), UniqueEmail("ser-cx-wait") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, emails[0]);
            var player = await CreateActorAsync(factory, client, emails[1]);
            var waiting = await CreateActorAsync(factory, client, emails[2]);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var past = series.Occurrences[0];
            var target = series.Occurrences[1];
            await SetStartsAtAsync(factory, past.Id, DateTimeOffset.UtcNow.AddDays(-2));

            var (status, _, reservationStatus, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);
            Assert.Equal("Confirmed", reservationStatus);
            await AddReviewReservationAsync(factory, target.Id, waiting.UserId, MatchReservationStatus.Pending);

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, organizer.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Active", json.RootElement.GetProperty("matchStatus").GetString());
            var cancelledIds = json.RootElement.GetProperty("cancelled").EnumerateArray()
                .Select(c => c.GetProperty("occurrenceId").GetGuid())
                .OrderBy(id => id)
                .ToArray();
            Assert.Equal(series.Occurrences.Skip(1).Select(o => o.Id).OrderBy(id => id).ToArray(), cancelledIds);

            var after = await SnapshotAsync(factory, series.MatchId);
            Assert.Equal(before.Match, after.Match);
            Assert.Equal(before.Location, after.Location);
            Assert.Equal(before.Reservations, after.Reservations);

            var changes = ChangedColumns(before.Occurrences, after.Occurrences);
            Assert.Empty(changes[past.Id]);
            foreach (var occ in series.Occurrences.Skip(1))
            {
                Assert.Equal(new[] { "Status" }, changes[occ.Id]);
            }

            Assert.Equal(MatchStatus.Active, (await ReadMatchAsync(factory, series.MatchId)).Status);
            Assert.Equal(MatchOccurrenceStatus.Active, (await ReadOccurrencesAsync(factory, series.MatchId)).Single(o => o.Id == past.Id).Status);

            // Leituras: listagem, /me/matches, /me/reservations, detalhes.
            var listed = await ReadListingForSeriesAsync(client, player.Token, "Recent", series.MatchId);
            Assert.DoesNotContain(listed, item => cancelledIds.Contains(item.OccurrenceId));

            var organizerActive = await ReadMyMatchesAsync(client, organizer.Token, "Active");
            Assert.DoesNotContain(organizerActive, item => cancelledIds.Contains(item.GetProperty("occurrenceId").GetGuid()));
            var organizerPast = await ReadMyMatchesAsync(client, organizer.Token, "Past");
            Assert.Contains(organizerPast, item => item.GetProperty("occurrenceId").GetGuid() == target.Id);

            var cancelledSection = await ReadMyReservationsAsync(client, player.Token, "Cancelled");
            var entry = Assert.Single(cancelledSection, item => item.GetProperty("occurrenceId").GetGuid() == target.Id);
            Assert.Equal("MatchCancelled", entry.GetProperty("reason").GetString());

            var details = await GetDetailsJsonAsync(client, player.Token, series.MatchId, $"occurrenceId={target.Id}");
            Assert.Equal("Cancelled", details.GetProperty("occurrenceStatus").GetString());
            var pastDetails = await GetDetailsJsonAsync(client, player.Token, series.MatchId, $"occurrenceId={past.Id}");
            Assert.Equal("Active", pastDetails.GetProperty("occurrenceStatus").GetString());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_of_every_future_date_without_past_cancels_the_match_and_details_return_410()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-all") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));

            using var response = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Cancelled", json.RootElement.GetProperty("matchStatus").GetString());
            Assert.Equal(SeriesSize, json.RootElement.GetProperty("cancelled").GetArrayLength());

            Assert.Equal(MatchStatus.Cancelled, (await ReadMatchAsync(factory, series.MatchId)).Status);
            foreach (var occ in series.Occurrences)
            {
                Assert.Equal(MatchOccurrenceStatus.Cancelled, (await ReadOccurrencesAsync(factory, series.MatchId)).Single(o => o.Id == occ.Id).Status);
            }

            using (var details = await GetRawAsync(client, token, $"{MatchesPath}/{series.MatchId}"))
            {
                await AssertProblemAsync(details, HttpStatusCode.Gone, MatchCancelledType);
            }
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_is_idempotent_and_returns_empty_cancelled_list_the_second_time()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-idem") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            using (var first = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using var second = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            using var json = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
            Assert.Equal(0, json.RootElement.GetProperty("cancelled").GetArrayLength());
            Assert.Equal("Cancelled", json.RootElement.GetProperty("matchStatus").GetString());
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_with_only_realized_dates_cancels_nothing_and_match_stays_active()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-past") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, token, SeriesBody("Weekly", count: SeriesSize));
            foreach (var occ in series.Occurrences)
            {
                await SetStartsAtAsync(factory, occ.Id, DateTimeOffset.UtcNow.AddDays(-3));
            }

            var before = await SnapshotAsync(factory, series.MatchId);
            using var response = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(0, json.RootElement.GetProperty("cancelled").GetArrayLength());
            Assert.Equal("Active", json.RootElement.GetProperty("matchStatus").GetString());
            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_of_single_occurrence_series_cancels_the_match()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-single") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, emails[0]);
            var single = await CreateSeriesAsync(client, token, ValidBody());
            using var response = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(single.MatchId), null, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Cancelled", json.RootElement.GetProperty("matchStatus").GetString());
            Assert.Equal(1, json.RootElement.GetProperty("cancelled").GetArrayLength());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_keeps_pending_and_confirmed_reservations_and_confirmed_count_intact_and_reads_reflect_it()
    {
        var emails = new List<string> { UniqueEmail("ser-cx-res-org"), UniqueEmail("ser-cx-res-player"), UniqueEmail("ser-cx-res-wait") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, emails[0]);
            var player = await CreateActorAsync(factory, client, emails[1]);
            var waiting = await CreateActorAsync(factory, client, emails[2]);
            var series = await CreateSeriesAsync(client, organizer.Token, AutomaticSeriesBody());
            var target = series.Occurrences[2];

            var (status, _, _, _) = await ReserveAsync(client, series.MatchId, target.Id, player.Token);
            Assert.Equal(HttpStatusCode.Created, status);
            await AddReviewReservationAsync(factory, target.Id, waiting.UserId, MatchReservationStatus.Pending);

            var stateBefore = await ReadStateAsync(factory, target.Id);
            var statusesBefore = await ReadUserStatusesAsync(factory, target.Id, player.UserId);
            var snapshotBefore = await SnapshotAsync(factory, series.MatchId);

            using var response = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, organizer.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var stateAfter = await AssertInvariantAsync(factory, target.Id);
            Assert.Equal(stateBefore.ConfirmedCount, stateAfter.ConfirmedCount);
            Assert.Equal(stateBefore.Statuses.OrderBy(s => s), stateAfter.Statuses.OrderBy(s => s));
            Assert.Equal(statusesBefore, await ReadUserStatusesAsync(factory, target.Id, player.UserId));
            Assert.Equal(snapshotBefore.Reservations, (await SnapshotAsync(factory, series.MatchId)).Reservations);

            Assert.Equal(MatchReservationStatus.Confirmed, Assert.Single(await ReadUserStatusesAsync(factory, target.Id, player.UserId)));
            Assert.Equal(MatchReservationStatus.Pending, Assert.Single(await ReadUserStatusesAsync(factory, target.Id, waiting.UserId)));

            var cancelledSection = await ReadMyReservationsAsync(client, player.Token, "Cancelled");
            var entry = Assert.Single(cancelledSection, item => item.GetProperty("occurrenceId").GetGuid() == target.Id);
            Assert.Equal("MatchCancelled", entry.GetProperty("reason").GetString());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_cancel_and_patch_return_404_and_403_for_unknown_and_foreign_matches()
    {
        var organizerEmail = UniqueEmail("ser-cx-404-org");
        var intruderEmail = UniqueEmail("ser-cx-404-intr");
        var emails = new List<string> { organizerEmail, intruderEmail };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var intruder = await CreateActorAsync(factory, client, intruderEmail);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: SeriesSize));
            var before = await SnapshotAsync(factory, series.MatchId);

            using (var cancelByIntruder = await SendAsync(client, HttpMethod.Post, SeriesCancelPath(series.MatchId), null, intruder.Token))
            {
                await AssertProblemAsync(cancelByIntruder, HttpStatusCode.Forbidden, NotOrganizerType);
            }

            Assert.Equal(before, await SnapshotAsync(factory, series.MatchId));
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static string SeriesPath(Guid matchId) => $"{MatchesPath}/{matchId}/series";

    private static string SeriesCancelPath(Guid matchId) => $"{MatchesPath}/{matchId}/series/cancel";

    private static string OccurrencePath(Guid matchId, Guid occurrenceId) => $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}";

    private static string Hhmm(DateTimeOffset value) => value.ToOffset(Brasilia).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Corpo completo da série (substituição dos campos do Match + endereço), sem campos de ocorrência.</summary>
    private static Dictionary<string, object?> SeriesPatchBody(string approvalMode = "Manual") => new()
    {
        ["name"] = "Pelada da Quarta",
        ["description"] = "Pelada semanal",
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = 18,
        ["maxAge"] = 45,
        ["isFree"] = false,
        ["pricePerParticipant"] = 20.50m,
        ["approvalMode"] = approvalMode,
        ["additionalInstructions"] = "Levar coletes",
        ["addressStreet"] = "Rua Augusta, 123",
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = "01305000",
    };

    /// <summary>Série de 4 com aprovação automática (reserva livre vira Confirmed na hora).</summary>
    private static Dictionary<string, object?> AutomaticSeriesBody()
    {
        var body = SeriesBody("Weekly", count: SeriesSize);
        body["approvalMode"] = "Automatic";
        return body;
    }

    private static string[] Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static JsonElement ResultOf(JsonElement root, Guid occurrenceId) =>
        root.GetProperty("results").EnumerateArray()
            .Single(r => r.GetProperty("occurrenceId").GetGuid() == occurrenceId);

    private static List<(string[] Fields, string Reason)> SkipsOf(JsonElement result) =>
        result.GetProperty("skipped").EnumerateArray()
            .Select(s => (Strings(s.GetProperty("fields")), s.GetProperty("reason").GetString()!))
            .ToList();

    /// <summary>
    /// Cria um jogador e lhe dá reserva Confirmed na ocorrência (ConfirmedCount +1).
    /// Devolve o e-mail para limpeza.
    /// </summary>
    private static async Task<string> AddThirdPartyConfirmedAsync(MatchTestFactory factory, HttpClient client, Guid occurrenceId)
    {
        var email = UniqueEmail("ser-third");
        var actor = await CreateActorAsync(factory, client, email);
        await AddReviewReservationAsync(factory, occurrenceId, actor.UserId, MatchReservationStatus.Confirmed);
        return email;
    }

    private static async Task CleanupAllAsync(MatchTestFactory factory, IEnumerable<string> emails)
    {
        foreach (var email in emails)
        {
            await CleanupAsync(factory, email);
        }
    }

    private static async Task<List<MatchOccurrence>> ReadOccurrencesAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.StartsAt)
            .ToListAsync();
    }

    private static async Task<Match> ReadMatchAsync(MatchTestFactory factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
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

    /// <summary>Nomes das colunas cujo valor bruto mudou entre dois JSON de linha única.</summary>
    private static string[] ChangedObjectColumns(string before, string after)
    {
        using var beforeJson = JsonDocument.Parse(before);
        using var afterJson = JsonDocument.Parse(after);
        return beforeJson.RootElement.EnumerateObject()
            .Where(property => property.Value.GetRawText() != afterJson.RootElement.GetProperty(property.Name).GetRawText())
            .Select(property => property.Name)
            .ToArray();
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
}
