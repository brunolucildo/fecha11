using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Gatilhos de notificação de Matches (spec 0018): R5 (partida atualizada,
/// só com descrição/instruções de fato alteradas) e R6 (partida cancelada,
/// com confirmados e pendentes, só para jogo futuro, idempotente). Confere
/// tipo, destinatário, ator e payload direto no banco por HTTP real.
/// </summary>
public sealed class NotificationTriggersMatchesTests
{
    private const string Prefix = "not-mat";
    private const string MatchesPath = "/api/v1/matches";

    // ---------------------------------------------------------------------
    // R5 — partida atualizada.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Single_match_description_change_notifies_confirmed_users_except_organizer()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r5s-org");
        var emailT = UniqueEmail($"{Prefix}-r5s-t");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

            var body = MatchCreationTests.ValidBody();
            body["description"] = "Descrição nova";

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchUpdated));
            Assert.Equal(orgId.ToString(), row.Payload["actorUserId"]);
            Assert.Equal(matchId.ToString(), row.Payload["matchId"]);
            Assert.Equal(occurrenceId.ToString(), row.Payload["occurrenceId"]);
            Assert.False(row.Payload.ContainsKey("occurrenceCount"));
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Additional_instructions_change_also_notifies()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r5i-org");
        var emailT = UniqueEmail($"{Prefix}-r5i-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

            var body = MatchCreationTests.ValidBody();
            body["additionalInstructions"] = "Chegar cedo";

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchUpdated));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Series_description_change_notifies_each_user_once_with_occurrence_count()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r5ser-org");
        var emailT = UniqueEmail($"{Prefix}-r5ser-t");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            var ids = series.Occurrences.Select(o => o.Id).ToList();

            // O mesmo usuário confirmado em duas datas: deve receber UMA notificação.
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[0], thirdId, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[1], thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/series", SeriesPatchBody("Descrição da série"), orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchUpdated));
            Assert.Equal("4", row.Payload["occurrenceCount"]);
            Assert.Equal(series.MatchId.ToString(), row.Payload["matchId"]);
            Assert.Contains(row.Payload["occurrenceId"], ids.Select(i => i.ToString()));
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Series_description_change_with_single_future_date_has_no_count_and_feed_links_occurrence()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r5one-org");
        var emailT = UniqueEmail($"{Prefix}-r5one-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, thirdToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            var ids = series.Occurrences.Select(o => o.Id).ToList();

            // Só a última data continua no futuro: a alteração afeta uma data futura.
            for (var i = 0; i < 3; i++)
            {
                await MoveStartsAtAsync(factory, ids[i], DateTimeOffset.UtcNow.AddHours(-1 - i));
            }

            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[3], thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/series", SeriesPatchBody("Descrição de uma data"), orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            // Com uma única data futura afetada, não grava contagem e o link leva à ocorrência.
            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchUpdated));
            Assert.False(row.Payload.ContainsKey("occurrenceCount"));
            Assert.Equal(ids[3].ToString(), row.Payload["occurrenceId"]);

            using var json = await GetJsonAsync(client, FeedPath, thirdToken);
            var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToList());
            Assert.Equal($"/matches/{series.MatchId}?occurrenceId={ids[3]}", item.GetProperty("link").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Series_description_change_with_two_future_dates_has_count_and_feed_links_match_only()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r5two-org");
        var emailT = UniqueEmail($"{Prefix}-r5two-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, thirdToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            var ids = series.Occurrences.Select(o => o.Id).ToList();

            // Duas datas futuras afetadas (as duas últimas).
            for (var i = 0; i < 2; i++)
            {
                await MoveStartsAtAsync(factory, ids[i], DateTimeOffset.UtcNow.AddHours(-1 - i));
            }

            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[2], thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/series", SeriesPatchBody("Descrição de duas datas"), orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchUpdated));
            Assert.Equal("2", row.Payload["occurrenceCount"]);
            Assert.Equal(series.MatchId.ToString(), row.Payload["matchId"]);

            using var json = await GetJsonAsync(client, FeedPath, thirdToken);
            var item = Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().ToList());
            Assert.Equal($"/matches/{series.MatchId}", item.GetProperty("link").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Capacity_only_change_does_not_notify()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-cap-org");
        var emailT = UniqueEmail($"{Prefix}-cap-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

            var body = MatchCreationTests.ValidBody();
            body["totalCapacity"] = 14;

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Theory]
    [InlineData("Pelada semanal")]
    [InlineData("  Pelada semanal  ")]
    public async Task Same_text_modulo_surrounding_spaces_does_not_notify(string description)
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-same-org");
        var emailT = UniqueEmail($"{Prefix}-same-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

            var body = MatchCreationTests.ValidBody();
            body["description"] = description;

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Occurrence_edit_never_notifies_even_with_confirmed_users()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-occ-org");
        var emailT = UniqueEmail($"{Prefix}-occ-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

            // Com confirmado de terceiro, mudar horário/mínimo dá 409 (match-frozen, 0006 R8):
            // o caso válido aqui é só a capacidade, que é o que a edição de ocorrência altera.
            var start = MatchCreationTests.FutureStart();
            var body = new Dictionary<string, object?>
            {
                ["startsAt"] = start,
                ["endsAt"] = start.AddHours(2),
                ["totalCapacity"] = 12,
                ["minimumPlayers"] = 6,
            };

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Series_dry_run_never_notifies_nor_persists()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-dry-org");
        var emailT = UniqueEmail($"{Prefix}-dry-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, series.Occurrences[0].Id, thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{series.MatchId}/series?dryRun=true", SeriesPatchBody("Só simulação"), orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
            Assert.NotEqual("Só simulação", await ReadMatchDescriptionAsync(factory, series.MatchId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Change_with_only_the_organizer_confirmed_notifies_nobody()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-solo-org");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await CreateMatchAsync(factory, client, orgToken);

            var body = MatchCreationTests.ValidBody();
            body["description"] = "Sem ninguém além do organizador";

            using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R6 — partida cancelada.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Cancelling_single_match_notifies_confirmed_and_pending_only_and_repeat_adds_nothing()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r6m-org");
        var emails = new[] { UniqueEmail($"{Prefix}-r6m-c"), UniqueEmail($"{Prefix}-r6m-p"), UniqueEmail($"{Prefix}-r6m-w"), UniqueEmail($"{Prefix}-r6m-r"), UniqueEmail($"{Prefix}-r6m-x") };

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var users = new List<Guid>();
            foreach (var email in emails)
            {
                users.Add((await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email)).UserId);
            }

            var (confirmed, pending, waitlisted, rejected, cancelled) = (users[0], users[1], users[2], users[3], users[4]);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, confirmed, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, pending, MatchReservationStatus.Pending);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, waitlisted, MatchReservationStatus.Waitlisted);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, rejected, MatchReservationStatus.Rejected);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, cancelled, MatchReservationStatus.Cancelled);

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            foreach (var user in new[] { confirmed, pending })
            {
                var row = Assert.Single(await ReadForUserAsync(factory, user, NotificationTypes.MatchCancelled));
                Assert.Equal(orgId.ToString(), row.Payload["actorUserId"]);
                Assert.Equal(occurrenceId.ToString(), row.Payload["occurrenceId"]);
            }

            foreach (var user in new[] { waitlisted, rejected, cancelled, orgId })
            {
                Assert.Equal(0, await CountAsync(factory, user));
            }

            using (await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, orgToken))
            {
            }

            Assert.Equal(1, await CountAsync(factory, confirmed, NotificationTypes.MatchCancelled));
            Assert.Equal(1, await CountAsync(factory, pending, NotificationTypes.MatchCancelled));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Cancelling_one_occurrence_notifies_once_and_repeating_it_adds_nothing()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r6o-org");
        var emailT = UniqueEmail($"{Prefix}-r6o-t");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);
            var path = $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}/cancel";

            using (var first = await SendJsonAsync(client, HttpMethod.Post, path, null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            using (await SendJsonAsync(client, HttpMethod.Post, path, null, orgToken))
            {
            }

            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchCancelled));
            Assert.Equal(occurrenceId.ToString(), row.Payload["occurrenceId"]);
            Assert.False(row.Payload.ContainsKey("occurrenceCount"));
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Cancelling_a_past_occurrence_or_match_notifies_nobody()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-past-org");
        var emailT = UniqueEmail($"{Prefix}-past-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);
            await MoveStartsAtAsync(factory, occurrenceId, DateTimeOffset.UtcNow.AddHours(-1));

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/occurrences/{occurrenceId}/cancel", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Cancelling_a_past_single_match_notifies_nobody()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-pastm-org");
        var emailT = UniqueEmail($"{Prefix}-pastm-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);
            await MoveStartsAtAsync(factory, occurrenceId, DateTimeOffset.UtcNow.AddHours(-1));

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Cancelling_series_notifies_once_per_user_with_occurrence_count()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r6s-org");
        var emailC = UniqueEmail($"{Prefix}-r6s-c");
        var emailP = UniqueEmail($"{Prefix}-r6s-p");
        var emailW = UniqueEmail($"{Prefix}-r6s-w");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (confirmedId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailC);
            var (pendingId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailP);
            var (waitlistedId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailW);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            var ids = series.Occurrences.Select(o => o.Id).ToList();

            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[0], confirmedId, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[1], confirmedId, MatchReservationStatus.Confirmed);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[2], pendingId, MatchReservationStatus.Pending);
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[3], waitlistedId, MatchReservationStatus.Waitlisted);

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/series/cancel", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var confirmedRow = Assert.Single(await ReadForUserAsync(factory, confirmedId, NotificationTypes.MatchCancelled));
            Assert.Equal("4", confirmedRow.Payload["occurrenceCount"]);
            Assert.Equal(series.MatchId.ToString(), confirmedRow.Payload["matchId"]);
            Assert.Contains(confirmedRow.Payload["occurrenceId"], ids.Select(i => i.ToString()));

            var pendingRow = Assert.Single(await ReadForUserAsync(factory, pendingId, NotificationTypes.MatchCancelled));
            Assert.Equal("4", pendingRow.Payload["occurrenceCount"]);

            Assert.Equal(0, await CountAsync(factory, waitlistedId));
            Assert.Equal(0, await CountAsync(factory, orgId));

            // Repetir a operação (já cancelada) não cria nada novo.
            using (await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/series/cancel", null, orgToken))
            {
            }

            Assert.Equal(1, await CountAsync(factory, confirmedId, NotificationTypes.MatchCancelled));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailC);
            await MatchCreationTests.CleanupAsync(factory, emailP);
            await MatchCreationTests.CleanupAsync(factory, emailW);
        }
    }

    [Fact]
    public async Task Series_cancel_with_a_single_remaining_date_has_no_count_and_keeps_occurrence()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r6one-org");
        var emailT = UniqueEmail($"{Prefix}-r6one-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            var ids = series.Occurrences.Select(o => o.Id).ToList();

            // Só a última data continua no futuro: a operação cancela uma data.
            for (var i = 0; i < 3; i++)
            {
                await MoveStartsAtAsync(factory, ids[i], DateTimeOffset.UtcNow.AddHours(-1 - i));
            }

            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, ids[3], thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/series/cancel", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var row = Assert.Single(await ReadForUserAsync(factory, thirdId, NotificationTypes.MatchCancelled));
            Assert.False(row.Payload.ContainsKey("occurrenceCount"));
            Assert.Equal(ids[3].ToString(), row.Payload["occurrenceId"]);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    [Fact]
    public async Task Series_cancel_dry_run_notifies_nobody_and_cancels_nothing()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r6dry-org");
        var emailT = UniqueEmail($"{Prefix}-r6dry-t");

        try
        {
            var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailT);
            var series = await MatchSeriesTests.CreateSeriesAsync(client, orgToken, MatchRecurrenceCreationTests.SeriesBody("Weekly", count: 4));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, series.Occurrences[0].Id, thirdId, MatchReservationStatus.Confirmed);

            using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{series.MatchId}/series/cancel?dryRun=true", null, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, thirdId));
            Assert.Equal(0, await CountAsync(factory, thirdId, NotificationTypes.MatchCancelled));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailT);
        }
    }

    // ---------------------------------------------------------------------
    // Auxiliares.
    // ---------------------------------------------------------------------

    /// <summary>Cria uma partida pela API e devolve o id dela e da primeira (única) ocorrência.</summary>
    private static async Task<(Guid MatchId, Guid OccurrenceId)> CreateMatchAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string token)
    {
        using var response = await MatchCreationTests.PostMatchAsync(client, MatchCreationTests.ValidBody(), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var matchId = json.RootElement.GetProperty("id").GetGuid();
        return (matchId, await FirstOccurrenceIdAsync(factory, matchId));
    }

    /// <summary>Corpo de <c>PATCH /series</c> com a descrição informada (demais campos iguais aos da criação).</summary>
    private static Dictionary<string, object?> SeriesPatchBody(string description) => new()
    {
        ["name"] = "Pelada da Quarta",
        ["description"] = description,
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = 18,
        ["maxAge"] = 45,
        ["isFree"] = false,
        ["pricePerParticipant"] = 20.50m,
        ["approvalMode"] = "Manual",
        ["additionalInstructions"] = "Levar coletes",
        ["addressStreet"] = "Rua Augusta, 123",
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = "01305000",
    };

    private static Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body,
        string token)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task MoveStartsAtAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, DateTimeOffset startsAt)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var updated = await db.Set<MatchOccurrence>()
            .Where(o => o.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.StartsAt, startsAt));
        Assert.Equal(1, updated);
    }

    private static async Task<string> ReadMatchDescriptionAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.Description).SingleAsync() ?? string.Empty;
    }
}
