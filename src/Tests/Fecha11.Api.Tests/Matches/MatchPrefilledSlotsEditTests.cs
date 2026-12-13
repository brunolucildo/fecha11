using System.Net;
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
using static Fecha11.Api.Tests.Matches.MatchSeriesTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0033 (fatia 4, R7/R8/R11): edição de <c>prefilledSlots</c> por data
/// (<c>PATCH /matches/{id}/occurrences/{occurrenceId}</c>) e a validação de capacidade
/// (<c>Confirmed + External</c>) em data, partida e série, contra Postgres real.
/// </summary>
public sealed class MatchPrefilledSlotsEditTests
{
    private const string ExceedType = "https://fecha11.app/errors/prefilled-slots-exceed-capacity";
    private const string CapacityBelowConfirmedType = "https://fecha11.app/errors/capacity-below-confirmed";
    private const string OccurrenceCancelledType = "https://fecha11.app/errors/occurrence-cancelled";

    private sealed record Created(Guid MatchId, Guid OccurrenceId);

    private static async Task<Created> CreateMatchAsync(HttpClient client, MatchTestFactory factory, string token, int capacity, int? prefilled)
    {
        var body = ValidBody();
        body["totalCapacity"] = capacity;
        body["minimumPlayers"] = 2;
        body["approvalMode"] = "Automatic";
        if (prefilled is not null)
        {
            body["prefilledSlots"] = prefilled;
        }

        using var response = await PostMatchAsync(client, body, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var matchId = json.RootElement.GetProperty("id").GetGuid();
        return new Created(matchId, await OccurrenceIdOfAsync(factory, matchId));
    }

    private static async Task<Guid> OccurrenceIdOfAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking().Where(o => o.MatchId == matchId).Select(o => o.Id).SingleAsync();
    }

    private static async Task<MatchOccurrence> ReadOccurrenceAsync(WebApplicationFactory<Program> factory, Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == occurrenceId);
    }

    private static Dictionary<string, object?> OccurrenceBody(int capacity, int? prefilled)
    {
        var start = FutureStart();
        var body = new Dictionary<string, object?>
        {
            ["startsAt"] = start,
            ["endsAt"] = start.AddHours(2),
            ["totalCapacity"] = capacity,
            ["minimumPlayers"] = 2,
        };
        if (prefilled is not null)
        {
            body["prefilledSlots"] = prefilled;
        }

        return body;
    }

    private static Task<HttpResponseMessage> PatchOccurrenceAsync(HttpClient client, Created match, object body, string token) =>
        SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{match.MatchId}/occurrences/{match.OccurrenceId}", body, token);

    private static async Task ReserveAsync(HttpClient client, Created match, string token)
    {
        using var response = await PostReservationAsync(client, match.MatchId, match.OccurrenceId, token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<(string? Type, int? Max, JsonElement Root)> ReadProblemAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement.Clone();
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        int? max = root.TryGetProperty("maxPrefilledSlots", out var m) ? m.GetInt32() : null;
        return (type, max, root);
    }

    /// <summary>15 vagas, 8 preenchidas (7 externos), organizador + 2 reservas confirmadas via API: ConfirmedCount 3.</summary>
    private static async Task<(Created Match, string OrganizerToken)> ArrangeAsync(
        MatchTestFactory factory, HttpClient client, string organizerEmail, params string[] playerEmails)
    {
        var organizer = await CreateActorAsync(factory, client, organizerEmail);
        var match = await CreateMatchAsync(client, factory, organizer.Token, 15, 8);
        foreach (var email in playerEmails)
        {
            var player = await CreateActorAsync(factory, client, email);
            await ReserveAsync(client, match, player.Token);
        }

        return (match, organizer.Token);
    }

    private static async Task CleanupAllAsync(MatchTestFactory factory, IEnumerable<string> emails)
    {
        foreach (var email in emails)
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Prefilled_above_the_room_left_by_confirmed_is_refused_with_409_and_max_and_nothing_changes()
    {
        var emails = new[] { UniqueEmail("pfe-org-a"), UniqueEmail("pfe-pl-a1"), UniqueEmail("pfe-pl-a2") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0], emails[1], emails[2]);
            Assert.Equal(3, (await ReadOccurrenceAsync(factory, match.OccurrenceId)).ConfirmedCount);

            using var refused = await PatchOccurrenceAsync(client, match, OccurrenceBody(15, 14), token);

            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var (type, max, _) = await ReadProblemAsync(refused);
            Assert.Equal(ExceedType, type);
            Assert.Equal(13, max); // 15 - 3 + 1
            var after = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(7, after.ExternalConfirmedCount);
            Assert.Equal(15, after.TotalCapacity);
            Assert.Equal(3, after.ConfirmedCount);

            // O próprio limite informado é aceito.
            using var atLimit = await PatchOccurrenceAsync(client, match, OccurrenceBody(15, 13), token);
            Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
            Assert.Equal(12, (await ReadOccurrenceAsync(factory, match.OccurrenceId)).ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Lowering_prefilled_to_five_returns_200_with_four_external_and_eight_open_slots()
    {
        var emails = new[] { UniqueEmail("pfe-org-b"), UniqueEmail("pfe-pl-b1"), UniqueEmail("pfe-pl-b2") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0], emails[1], emails[2]);

            using var response = await PatchOccurrenceAsync(client, match, OccurrenceBody(15, 5), token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(5, json.RootElement.GetProperty("occurrence").GetProperty("prefilledSlots").GetInt32());
            var stored = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(4, stored.ExternalConfirmedCount);
            Assert.Equal(3, stored.ConfirmedCount);

            var details = await GetDetailsJsonAsync(client, token, match.MatchId, null);
            Assert.Equal(8, details.GetProperty("availableSlots").GetInt32());
            Assert.Equal(5, details.GetProperty("prefilledSlots").GetInt32());
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Capacity_nine_is_refused_and_ten_is_accepted_when_confirmed_plus_external_is_ten()
    {
        var emails = new[] { UniqueEmail("pfe-org-c"), UniqueEmail("pfe-pl-c1"), UniqueEmail("pfe-pl-c2") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0], emails[1], emails[2]);

            using var refused = await PatchOccurrenceAsync(client, match, OccurrenceBody(9, null), token);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var (type, _, root) = await ReadProblemAsync(refused);
            Assert.Equal(CapacityBelowConfirmedType, type);
            Assert.Contains("10", root.GetProperty("detail").GetString());
            Assert.Equal(15, (await ReadOccurrenceAsync(factory, match.OccurrenceId)).TotalCapacity);

            using var accepted = await PatchOccurrenceAsync(client, match, OccurrenceBody(10, null), token);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            var stored = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(10, stored.TotalCapacity);
            Assert.Equal(7, stored.ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Capacity_and_prefilled_change_together_in_one_edit_and_absent_prefilled_keeps_external()
    {
        var emails = new[] { UniqueEmail("pfe-org-d"), UniqueEmail("pfe-pl-d1") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0], emails[1]);

            // Capacidade 15 -> 6 junto com prefilled 5 (4 externos): 2 + 4 = 6, cabe só pelos valores finais.
            using var both = await PatchOccurrenceAsync(client, match, OccurrenceBody(6, 5), token);
            Assert.Equal(HttpStatusCode.OK, both.StatusCode);
            var stored = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(6, stored.TotalCapacity);
            Assert.Equal(4, stored.ExternalConfirmedCount);

            // Ausente (e null explícito) mantém os externos.
            using var absent = await PatchOccurrenceAsync(client, match, OccurrenceBody(8, null), token);
            Assert.Equal(HttpStatusCode.OK, absent.StatusCode);
            Assert.Equal(4, (await ReadOccurrenceAsync(factory, match.OccurrenceId)).ExternalConfirmedCount);

            var withNull = OccurrenceBody(9, null);
            withNull["prefilledSlots"] = null;
            using var explicitNull = await PatchOccurrenceAsync(client, match, withNull, token);
            Assert.Equal(HttpStatusCode.OK, explicitNull.StatusCode);
            var final = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(4, final.ExternalConfirmedCount);
            Assert.Equal(9, final.TotalCapacity);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(16)]
    public async Task Prefilled_outside_one_to_capacity_is_a_400_field_error_and_changes_nothing(int prefilled)
    {
        var emails = new[] { UniqueEmail($"pfe-org-e{prefilled + 1}") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0]);

            using var response = await PatchOccurrenceAsync(client, match, OccurrenceBody(15, prefilled), token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Contains(
                json.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name),
                name => string.Equals(name, "prefilledSlots", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(7, (await ReadOccurrenceAsync(factory, match.OccurrenceId)).ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Cancelled_occurrence_refuses_a_prefilled_edit()
    {
        var emails = new[] { UniqueEmail("pfe-org-f") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, emails[0]);
            var series = await CreateSeriesAsync(client, organizer.Token, SeriesBody("Weekly", count: 2));
            var target = series.Occurrences[0];
            using (var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/occurrences/{target.Id}/cancel", null, organizer.Token))
            {
                Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
            }

            var body = OccurrenceBody(10, 3);
            body["startsAt"] = target.StartsAt;
            body["endsAt"] = target.EndsAt;
            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/occurrences/{target.Id}", body, organizer.Token);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(OccurrenceCancelledType, (await ReadProblemAsync(response)).Type);
            Assert.Equal(0, (await ReadOccurrenceAsync(factory, target.Id)).ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Match_edit_checks_confirmed_plus_external_and_never_changes_external()
    {
        var emails = new[] { UniqueEmail("pfe-org-g") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (match, token) = await ArrangeAsync(factory, client, emails[0]);

            // 1 confirmado + 7 externos = 8: capacidade 7 recusa, 8 aceita.
            using var refused = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{match.MatchId}", MatchPatchBody(7), token);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(CapacityBelowConfirmedType, (await ReadProblemAsync(refused)).Type);

            using var accepted = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{match.MatchId}", MatchPatchBody(8), token);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            var stored = await ReadOccurrenceAsync(factory, match.OccurrenceId);
            Assert.Equal(8, stored.TotalCapacity);
            Assert.Equal(7, stored.ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Series_edit_skips_the_date_whose_capacity_would_fall_below_confirmed_plus_external_and_keeps_external()
    {
        var emails = new[] { UniqueEmail("pfe-org-h") };
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, emails[0]);
            var body = SeriesBody("Weekly", count: 2);
            body["totalCapacity"] = 15;
            body["minimumPlayers"] = 2;
            body["prefilledSlots"] = 5; // 4 externos em todas as datas
            var series = await CreateSeriesAsync(client, organizer.Token, body);
            var first = series.Occurrences[0];
            var second = series.Occurrences[1];
            await SetExternalAsync(factory, second.Id, 9); // 1 + 9 = 10

            var patch = SeriesPatchBodyFor();
            patch["totalCapacity"] = 8;
            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/series", patch, organizer.Token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var results = json.RootElement.GetProperty("results").EnumerateArray().ToList();
            var secondResult = results.Single(r => r.GetProperty("occurrenceId").GetGuid() == second.Id);
            Assert.Contains(secondResult.GetProperty("skipped").EnumerateArray(),
                s => s.GetProperty("reason").GetString() == SeriesSkipReasons.CapacityBelowConfirmed);

            var firstAfter = await ReadOccurrenceAsync(factory, first.Id);
            var secondAfter = await ReadOccurrenceAsync(factory, second.Id);
            Assert.Equal(8, firstAfter.TotalCapacity);
            Assert.Equal(4, firstAfter.ExternalConfirmedCount);
            Assert.Equal(15, secondAfter.TotalCapacity);
            Assert.Equal(9, secondAfter.ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAllAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Prefilled_patch_racing_automatic_reservations_never_exceeds_capacity_and_never_returns_5xx()
    {
        const int players = 6;
        const int rounds = 8;
        var organizerEmail = UniqueEmail("pfe-cc-org");
        var playerEmails = Enumerable.Range(0, players).Select(i => UniqueEmail($"pfe-cc-p{i}")).ToArray();
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var organizer = await CreateActorAsync(factory, client, organizerEmail);
            var tokens = new List<string>();
            foreach (var email in playerEmails)
            {
                tokens.Add((await CreateActorAsync(factory, client, email)).Token);
            }

            var patchWins = 0;
            var patchRefused = 0;
            for (var round = 0; round < rounds; round++)
            {
                var match = await CreateMatchAsync(client, factory, organizer.Token, 15, 8);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                // prefilled 12 = 11 externos: sobra espaço para apenas 3 reservas (1 + 11 + 3 = 15).
                var patchTask = Task.Run(async () =>
                {
                    await release.Task;
                    using var response = await PatchOccurrenceAsync(client, match, OccurrenceBody(15, 12), organizer.Token);
                    return (response.StatusCode, Problem: response.StatusCode == HttpStatusCode.Conflict ? (await ReadProblemAsync(response)).Type : null);
                });
                var reserveTasks = tokens.Select(token => Task.Run(async () =>
                {
                    await release.Task;
                    using var response = await PostReservationAsync(client, match.MatchId, match.OccurrenceId, token);
                    return response.StatusCode;
                })).ToArray();

                release.SetResult();
                var patch = await patchTask.WaitAsync(TimeSpan.FromSeconds(90));
                var reserves = await Task.WhenAll(reserveTasks).WaitAsync(TimeSpan.FromSeconds(90));

                Assert.DoesNotContain(reserves, s => (int)s >= 500);
                Assert.True(patch.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"PATCH devolveu {(int)patch.StatusCode}.");
                if (patch.StatusCode == HttpStatusCode.OK)
                {
                    patchWins++;
                }
                else
                {
                    patchRefused++;
                    Assert.Equal(ExceedType, patch.Problem);
                }

                var state = await AssertInvariantAsync(factory, match.OccurrenceId);
                var stored = await ReadOccurrenceAsync(factory, match.OccurrenceId);
                Assert.True(state.ConfirmedCount + stored.ExternalConfirmedCount <= stored.TotalCapacity,
                    $"Soma {state.ConfirmedCount}+{stored.ExternalConfirmedCount} acima de {stored.TotalCapacity}.");
                Assert.Equal(1 + reserves.Count(s => s == HttpStatusCode.Created), state.ConfirmedCount);
            }

            Assert.Equal(rounds, patchWins + patchRefused);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAllAsync(factory, playerEmails);
        }
    }

    private static Dictionary<string, object?> MatchPatchBody(int capacity)
    {
        var body = ValidBody();
        body["approvalMode"] = "Automatic";
        body["totalCapacity"] = capacity;
        body["minimumPlayers"] = 2;
        return body;
    }

    private static Dictionary<string, object?> SeriesPatchBodyFor() => new()
    {
        ["name"] = "Pelada da Quarta",
        ["description"] = "Pelada semanal",
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = 18,
        ["maxAge"] = 45,
        ["isFree"] = false,
        ["pricePerParticipant"] = 20.50m,
        ["approvalMode"] = "Automatic",
        ["additionalInstructions"] = "Levar coletes",
        ["addressStreet"] = "Rua Augusta, 123",
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = "01305000",
    };

    private static async Task SetExternalAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, int external)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE \"MatchOccurrences\" SET \"ExternalConfirmedCount\" = {external} WHERE \"Id\" = {occurrenceId}");
    }
}
