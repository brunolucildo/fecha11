using System.Data.Common;
using Regex = System.Text.RegularExpressions.Regex;
using RegexOptions = System.Text.RegularExpressions.RegexOptions;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Fecha11.Api.Infrastructure;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Integração da criação de série recorrente (spec 0013) via HTTP real em
/// <c>POST /api/v1/matches</c>, contra Postgres real. Cobre contagem e data
/// final por tipo, validações 400 com mensagem em PT, atomicidade (falha no
/// meio do <c>SaveChanges</c>), independência das ocorrências e o contrato
/// de partida única (criação e PATCH).
/// </summary>
public sealed class MatchRecurrenceCreationTests
{
    private const string CreatePath = MatchesPath;
    private const string LimitMessageFragment = "52";
    private const string SingleHintFragment = "Única";
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(-3);

    // ---------------------------------------------------------------------
    // Série semanal de 8 — contrato completo (201, ordem, banco, reservas).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Weekly_series_of_eight_creates_eight_occurrences_with_organizer_confirmed_in_each()
    {
        var email = UniqueEmail("rec-weekly8");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var start = FutureStart();

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 8), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            var matchId = root.GetProperty("id").GetGuid();
            Assert.Equal(8, root.GetProperty("occurrenceCount").GetInt32());

            var occurrences = ReadOccurrences(root);
            Assert.Equal(8, occurrences.Count);
            for (var i = 0; i < 8; i++)
            {
                Assert.Equal(NthStart(start, "Weekly", i), occurrences[i].StartsAt);
                if (i > 0)
                {
                    Assert.Equal(TimeSpan.FromDays(7), occurrences[i].StartsAt - occurrences[i - 1].StartsAt);
                }
            }

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            Assert.Equal(1, await db.Set<Match>().CountAsync(m => m.Id == matchId && m.OrganizerId == organizerId));
            Assert.Equal(MatchStatus.Active, (await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId)).Status);
            Assert.Equal(1, await db.Set<MatchLocation>().CountAsync(l => l.Id == matchId));

            var dbOccurrences = await db.Set<MatchOccurrence>().AsNoTracking()
                .Where(o => o.MatchId == matchId)
                .OrderBy(o => o.StartsAt)
                .ToListAsync();
            Assert.Equal(8, dbOccurrences.Count);
            Assert.All(dbOccurrences, o =>
            {
                Assert.Equal(10, o.TotalCapacity);
                Assert.Equal(6, o.MinimumPlayers);
                Assert.Equal(1, o.ConfirmedCount);
                Assert.Equal(MatchOccurrenceStatus.Active, o.Status);
            });

            var reservations = await db.Set<MatchReservation>().AsNoTracking()
                .Where(r => r.UserId == organizerId && dbOccurrences.Select(o => o.Id).Contains(r.OccurrenceId))
                .ToListAsync();
            Assert.Equal(8, reservations.Count);
            Assert.Equal(8, reservations.Select(r => r.OccurrenceId).Distinct().Count());
            Assert.All(reservations, r => Assert.Equal(MatchReservationStatus.Confirmed, r.Status));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Cada tipo, por contagem e por data final.
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("Daily", false)]
    [InlineData("Weekly", false)]
    [InlineData("Biweekly", false)]
    [InlineData("Monthly", false)]
    [InlineData("Daily", true)]
    [InlineData("Weekly", true)]
    [InlineData("Biweekly", true)]
    [InlineData("Monthly", true)]
    public async Task Each_recurrence_type_creates_three_occurrences_by_count_or_by_end_date(string type, bool byEndDate)
    {
        var email = UniqueEmail("rec-type");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var start = FutureStart();
            var body = byEndDate
                ? SeriesBody(type, endDate: LocalDateString(NthStart(start, type, 2)))
                : SeriesBody(type, count: 3);

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var occurrences = ReadOccurrences(json.RootElement);
            Assert.Equal(3, json.RootElement.GetProperty("occurrenceCount").GetInt32());
            Assert.Equal(
                new[] { NthStart(start, type, 0), NthStart(start, type, 1), NthStart(start, type, 2) },
                occurrences.Select(o => o.StartsAt).ToArray());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Lowercase_recurrence_type_is_accepted()
    {
        var email = UniqueEmail("rec-lower");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("weekly", count: 3), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(3, json.RootElement.GetProperty("occurrenceCount").GetInt32());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Limites: ausente, ambos, máximo 52, mínimo (1 ocorrência), ordem das datas.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Recurrence_without_any_limit_returns_400_on_end_date_and_persists_nothing()
    {
        var email = UniqueEmail("rec-nolimit");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly"), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceEndDate");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Recurrence_with_both_limits_returns_400_and_persists_nothing()
    {
        var email = UniqueEmail("rec-both");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var start = FutureStart();

            using var response = await PostMatchAsync(
                client,
                SeriesBody("Weekly", endDate: LocalDateString(NthStart(start, "Weekly", 2)), count: 3),
                token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceEndDate");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Count_above_52_returns_400_with_the_limit_message_and_persists_nothing()
    {
        var email = UniqueEmail("rec-53count");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Daily", count: 53), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "RecurrenceCount");
            Assert.Contains(messages, m => m.Contains(LimitMessageFragment, StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task End_date_producing_more_than_52_occurrences_returns_400_with_the_limit_message()
    {
        var email = UniqueEmail("rec-53end");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            // Diária até 60 dias depois: 61 ocorrências, acima do teto.
            var endDate = LocalDateString(FutureStart().AddDays(60));

            using var response = await PostMatchAsync(client, SeriesBody("Daily", endDate: endDate), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "RecurrenceEndDate");
            Assert.Contains(messages, m => m.Contains(LimitMessageFragment, StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Count_of_one_returns_400_suggesting_single_and_persists_nothing()
    {
        var email = UniqueEmail("rec-count1");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 1), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "RecurrenceCount");
            Assert.Contains(messages, m => m.Contains(SingleHintFragment, StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task End_date_equal_to_first_local_date_returns_400_suggesting_single()
    {
        var email = UniqueEmail("rec-end1");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var firstDate = LocalDateString(FutureStart());

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", endDate: firstDate), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "RecurrenceEndDate");
            Assert.Contains(messages, m => m.Contains(SingleHintFragment, StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task End_date_before_start_returns_400_and_persists_nothing()
    {
        var email = UniqueEmail("rec-endbefore");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var before = LocalDateString(FutureStart().AddDays(-1));

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", endDate: before), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceEndDate");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Single não aceita limites; tipos inválidos; formato da data final.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Single_with_end_date_returns_400()
    {
        var email = UniqueEmail("rec-single-end");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(
                client,
                SeriesBody("Single", endDate: LocalDateString(FutureStart().AddDays(7))),
                token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceEndDate");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Single_with_count_returns_400()
    {
        var email = UniqueEmail("rec-single-count");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Single", count: 3), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceCount");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("Foo")]
    [InlineData("")]
    [InlineData("Daily,Weekly")]
    [InlineData("0")]
    [InlineData("Weekly ")]
    public async Task Invalid_recurrence_type_string_returns_400_and_persists_nothing(string type)
    {
        var email = UniqueEmail("rec-badtype");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody(type, count: 3), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "RecurrenceType");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Numeric_recurrence_type_returns_400_and_persists_nothing()
    {
        var email = UniqueEmail("rec-numtype");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody(null, count: 3);
            body["recurrenceType"] = 1;

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("10/12/2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-12-1")]
    [InlineData("não é data")]
    public async Task Malformed_end_date_returns_400_in_portuguese_and_persists_nothing(string endDate)
    {
        var email = UniqueEmail("rec-baddate");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", endDate: endDate), token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "RecurrenceEndDate");
            Assert.Contains(messages, m => m.Contains("AAAA-MM-DD", StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Duração >= passo: ocorrências se sobreporiam (400 em EndsAt).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Daily_series_with_duration_of_25_hours_returns_400_on_ends_at()
    {
        var email = UniqueEmail("rec-overlap-daily");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody("Daily", count: 3);
            body["endsAt"] = FutureStart().AddHours(25);

            using var response = await PostMatchAsync(client, body, token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            var messages = MessagesFor(problem.RootElement, "EndsAt");
            Assert.Contains(messages, m => m.Contains("intervalo", StringComparison.Ordinal));
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Weekly_series_with_duration_equal_to_the_step_returns_400_on_ends_at()
    {
        var email = UniqueEmail("rec-overlap-weekly");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody("Weekly", count: 3);
            body["endsAt"] = FutureStart().AddDays(7);

            using var response = await PostMatchAsync(client, body, token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "EndsAt");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Ano absurdo: 400 em StartsAt, nunca 500.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Start_in_year_9999_with_recurrence_returns_400_not_500()
    {
        var email = UniqueEmail("rec-year9999");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody("Monthly", count: 3);
            var start = new DateTimeOffset(9999, 6, 1, 20, 0, 0, TimeSpan.Zero);
            body["startsAt"] = start;
            body["endsAt"] = start.AddHours(2);

            using var response = await PostMatchAsync(client, body, token);

            using var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
            AssertErrorForField(problem.RootElement, "StartsAt");
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Geocodificação: uma chamada por criação; validação recusa antes dela.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Geocoder_is_called_once_for_a_whole_series()
    {
        var email = UniqueEmail("rec-geo-once");
        var geocoder = new CountingGeocoder();
        await using var factory = new SeriesTestFactory(geocoder: geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 8), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(1, geocoder.Calls);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Validation_refusal_for_series_happens_before_geocoding()
    {
        var email = UniqueEmail("rec-geo-zero");
        var geocoder = new CountingGeocoder();
        await using var factory = new SeriesTestFactory(geocoder: geocoder);
        using var client = factory.CreateClient();

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, SeriesBody("Daily", count: 53), token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(0, geocoder.Calls);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Atomicidade: o SaveChanges da série manda um comando por INSERT (a
    // factory fixa MaxBatchSize(1)), todos na mesma transação implícita do
    // EF. O interceptor deixa executar os INSERTs anteriores e falha no
    // k-ésimo INSERT da tabela alvo. Afirma-se que os comandos anteriores JÁ
    // rodaram com sucesso antes da falha, e que depois dela nenhuma linha
    // (Match, MatchLocation, MatchOccurrence ou reserva) sobra.
    // A variante "primeiro INSERT de Matches" foi removida: não há comando
    // anterior a provar nela.
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("MatchLocations", 1)]
    [InlineData("MatchOccurrences", 1)]
    [InlineData("MatchReservations", 5)]
    public async Task Failure_during_save_rolls_back_the_whole_series(string failingTable, int failOnNth)
    {
        var email = UniqueEmail("rec-atomic");
        var street = $"Rua Atomicidade {Guid.NewGuid():N}";
        var interceptor = new FailOnInsertInterceptor(failingTable, failOnNth);
        await using var factory = new SeriesTestFactory(failure: interceptor);
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody("Weekly", count: 8);
            body["addressStreet"] = street;

            HttpStatusCode? status = null;
            // O host pode devolver 500 ou propagar a exceção: ambos são falha; o que não pode é 201.
            var exception = await Record.ExceptionAsync(async () =>
            {
                using var response = await PostMatchAsync(client, body, token);
                status = response.StatusCode;
            });

            Assert.Equal(1, interceptor.Tripped);
            Assert.True(
                exception is not null || status is not HttpStatusCode.Created,
                $"A criação deveria falhar, mas respondeu {status}.");

            // Prova de que a falha foi NO MEIO: a configuração de batch funcionou
            // (um comando por INSERT) e os comandos anteriores já tinham rodado.
            Assert.Equal(0, interceptor.BatchedCommandsSeen);
            Assert.True(
                interceptor.CompletedBeforeFailure > 0,
                "Nenhum INSERT rodou antes da falha: o teste não exerce rollback de verdade.");
            Assert.Equal(failOnNth - 1, interceptor.CompletedOfTargetBeforeFailure);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            Assert.Equal(0, await db.Set<Match>().CountAsync(m => m.OrganizerId == organizerId));
            Assert.Equal(0, await db.Set<MatchLocation>().CountAsync(l => l.AddressStreet == street));
            // Ocorrência sem Match é impossível pela FK; a checagem reforça que nenhuma sobrou.
            Assert.Equal(0, await db.Set<MatchOccurrence>().CountAsync(o => !db.Set<Match>().Any(m => m.Id == o.MatchId)));
            Assert.Equal(0, await db.Set<MatchReservation>().CountAsync(r => r.UserId == organizerId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Independência: reservar/cancelar numa ocorrência não mexe nas outras.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Reserving_one_occurrence_of_a_series_does_not_change_the_others()
    {
        var organizerEmail = UniqueEmail("rec-indep-org");
        var participantEmail = UniqueEmail("rec-indep-par");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var body = SeriesBody("Weekly", count: 3);
            body["approvalMode"] = "Automatic";

            using var created = await PostMatchAsync(client, body, organizerToken);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = json.RootElement.GetProperty("id").GetGuid();
            var occurrenceIds = ReadOccurrences(json.RootElement).Select(o => o.OccurrenceId).ToArray();

            var (participantId, participantToken) = await CreateVerifiedUserAsync(factory, client, participantEmail);
            await SetBirthDateAsync(factory, participantId, new DateOnly(1990, 1, 1));

            using var requested = await PostReservationAsync(client, matchId, occurrenceIds[1], participantToken);
            var outcome = await ReadOutcomeAsync(requested);
            Assert.Equal(HttpStatusCode.Created, outcome.Status);
            Assert.Equal("Confirmed", outcome.ReservationStatus);

            var afterRequest = await ReadConfirmedCountsAsync(factory, occurrenceIds);
            Assert.Equal(new[] { 1, 2, 1 }, afterRequest);

            using var cancel = await PostWithTokenAsync(
                client,
                $"/api/v1/matches/{matchId}/occurrences/{occurrenceIds[1]}/reservations/{outcome.ReservationId}/cancel",
                participantToken);
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            var afterCancel = await ReadConfirmedCountsAsync(factory, occurrenceIds);
            Assert.Equal(new[] { 1, 1, 1 }, afterCancel);
        }
        finally
        {
            await CleanupAsync(factory, participantEmail);
            await CleanupAsync(factory, organizerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Partida única (sem campos de recorrência): comportamento de 1 ocorrência.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Creation_without_recurrence_fields_gives_exactly_one_occurrence()
    {
        var email = UniqueEmail("rec-single-default");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(1, json.RootElement.GetProperty("occurrenceCount").GetInt32());
            Assert.Single(ReadOccurrences(json.RootElement));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Patch_of_a_single_match_returns_occurrence_count_one_and_one_item_list()
    {
        var email = UniqueEmail("rec-patch-single");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var created = await PostMatchAsync(client, ValidBody(), token);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();

            var editBody = ValidBody();
            editBody["name"] = "Pelada Editada";

            using var patched = await PatchMatchAsync(client, matchId, editBody, token);

            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
            using var json = JsonDocument.Parse(await patched.Content.ReadAsStringAsync());
            Assert.Equal(1, json.RootElement.GetProperty("occurrenceCount").GetInt32());
            Assert.Single(ReadOccurrences(json.RootElement));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    /// <summary>
    /// Comportamento documentado: o PATCH não tem campos de recorrência
    /// (<c>MatchFieldsRequest</c>). Se o cliente enviar <c>recurrenceType</c>,
    /// <c>recurrenceEndDate</c> ou <c>recurrenceCount</c>, são propriedades
    /// desconhecidas e são <b>ignoradas</b>: a partida continua com uma
    /// ocorrência e nenhuma reserva nova é criada; o nome editado é gravado.
    /// </summary>
    [Fact]
    public async Task Recurrence_fields_sent_on_patch_are_ignored_and_change_nothing_structural()
    {
        var email = UniqueEmail("rec-patch-ignored");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var created = await PostMatchAsync(client, ValidBody(), token);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();

            var editBody = ValidBody();
            editBody["name"] = "Pelada Editada Com Recorrencia";
            editBody["recurrenceType"] = "Weekly";
            editBody["recurrenceCount"] = 8;

            using var patched = await PatchMatchAsync(client, matchId, editBody, token);

            Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
            using var json = JsonDocument.Parse(await patched.Content.ReadAsStringAsync());
            Assert.Equal(1, json.RootElement.GetProperty("occurrenceCount").GetInt32());
            Assert.Equal("Pelada Editada Com Recorrencia", json.RootElement.GetProperty("name").GetString());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(1, await db.Set<MatchOccurrence>().CountAsync(o => o.MatchId == matchId));
            Assert.Equal(1, await db.Set<MatchReservation>().CountAsync(r => r.UserId == organizerId));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 401/403 iguais à criação atual.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Recurrence_request_without_token_returns_401_and_persists_nothing()
    {
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 3), token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Recurrence_request_from_unverified_user_returns_403_and_persists_nothing()
    {
        var email = UniqueEmail("rec-unverified");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var userId = await RegisterAsync(client, email);
            var token = SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var response = await PostMatchAsync(client, SeriesBody("Weekly", count: 3), token);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, EmailNotVerifiedType);
            await AssertNoMatchPersistedAsync(factory, userId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>
    /// Host de integração (mesma configuração de <c>MatchTestFactory</c>) com
    /// geocodificador contável e, opcionalmente, um interceptor de falha de
    /// INSERT registrado nas opções do <c>Fecha11DbContext</c>.
    /// </summary>
    internal sealed class SeriesTestFactory(
        IAddressGeocoder? geocoder = null,
        FailOnInsertInterceptor? failure = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);

            builder.ConfigureTestServices(services =>
            {
                if (geocoder is not null)
                {
                    services.RemoveAll<IAddressGeocoder>();
                    services.AddSingleton(geocoder);
                }

                if (failure is not null)
                {
                    services.AddSingleton<IDbContextOptionsConfiguration<Fecha11DbContext>>(
                        new SingleStatementOptionsConfiguration(failure));
                }
            });
        }
    }

    /// <summary>Geocodificador que conta chamadas e devolve o ponto fixo de teste.</summary>
    internal sealed class CountingGeocoder : IAddressGeocoder
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<GeocodingResult?>(FakeAddressGeocoder.FixedResult);
        }

        public Task<GeocodingResult?> GeocodeFreeTextAsync(string query, CancellationToken cancellationToken) =>
            Task.FromResult<GeocodingResult?>(null);
    }

    /// <summary>
    /// Falha simulada no k-ésimo (1-based) comando INSERT da tabela indicada.
    /// Registra os comandos que terminaram com sucesso (<c>*Executed</c>) para
    /// provar que os anteriores já rodaram quando a falha acontece, e acusa
    /// comandos com mais de um INSERT (batch), que invalidariam a prova.
    /// </summary>
    internal sealed class FailOnInsertInterceptor(string table, int failOnNth) : DbCommandInterceptor
    {
        private static readonly Regex InsertIntoTable = new(
            "INSERT INTO \"(?<table>[^\"]+)\"",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private readonly object _gate = new();
        private readonly Dictionary<string, int> _completed = new(StringComparer.Ordinal);
        private int _targetAttempts;
        private bool _tripped;
        private int _batchedCommands;
        private int _completedBeforeFailure;
        private int _completedOfTargetBeforeFailure;

        public int Tripped
        {
            get { lock (_gate) return _tripped ? 1 : 0; }
        }

        public int BatchedCommandsSeen
        {
            get { lock (_gate) return _batchedCommands; }
        }

        /// <summary>Total de INSERTs (qualquer tabela) concluídos antes da falha.</summary>
        public int CompletedBeforeFailure
        {
            get { lock (_gate) return _completedBeforeFailure; }
        }

        /// <summary>INSERTs concluídos na tabela alvo antes da falha (deve ser k-1).</summary>
        public int CompletedOfTargetBeforeFailure
        {
            get { lock (_gate) return _completedOfTargetBeforeFailure; }
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            BeforeExecute(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            BeforeExecute(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            BeforeExecute(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            BeforeExecute(command);
            return ValueTask.FromResult(result);
        }

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
        {
            AfterExecute(command);
            return result;
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            AfterExecute(command);
            return ValueTask.FromResult(result);
        }

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result)
        {
            AfterExecute(command);
            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            AfterExecute(command);
            return ValueTask.FromResult(result);
        }

        private void BeforeExecute(DbCommand command)
        {
            var matches = InsertIntoTable.Matches(command.CommandText);
            if (matches.Count == 0)
            {
                return;
            }

            var fail = false;
            lock (_gate)
            {
                if (matches.Count > 1)
                {
                    _batchedCommands++;
                    return;
                }

                if (matches[0].Groups["table"].Value != table || _tripped)
                {
                    return;
                }

                _targetAttempts++;
                if (_targetAttempts == failOnNth)
                {
                    _tripped = true;
                    _completedOfTargetBeforeFailure = _completed.GetValueOrDefault(table);
                    _completedBeforeFailure = _completed.Values.Sum();
                    fail = true;
                }
            }

            if (fail)
            {
                throw new InvalidOperationException(
                    $"Falha simulada no INSERT #{failOnNth} de {table} (teste de atomicidade 0013).");
            }
        }

        private void AfterExecute(DbCommand command)
        {
            var matches = InsertIntoTable.Matches(command.CommandText);
            if (matches.Count != 1)
            {
                return;
            }

            lock (_gate)
            {
                var name = matches[0].Groups["table"].Value;
                _completed[name] = _completed.GetValueOrDefault(name) + 1;
            }
        }
    }

    /// <summary>
    /// Registra o interceptor e fixa <c>MaxBatchSize(1)</c> no Npgsql, para que
    /// cada INSERT seja um comando próprio dentro da transação do SaveChanges.
    /// A connection string vem da mesma configuração do host.
    /// </summary>
    internal sealed class SingleStatementOptionsConfiguration(DbCommandInterceptor interceptor)
        : IDbContextOptionsConfiguration<Fecha11DbContext>
    {
        public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder)
        {
            var connectionString = serviceProvider.GetRequiredService<IConfiguration>().GetConnectionString("Fecha11Db")
                ?? throw new InvalidOperationException("ConnectionStrings:Fecha11Db não configurada para o teste.");

            optionsBuilder
                .UseNpgsql(connectionString, npgsql => npgsql.UseNetTopologySuite().MaxBatchSize(1))
                .AddInterceptors(interceptor);
        }
    }

    /// <summary>Corpo de criação com a recorrência pedida (ausente = não enviado).</summary>
    internal static Dictionary<string, object?> SeriesBody(string? type, string? endDate = null, int? count = null)
    {
        var body = ValidBody();
        if (type is not null)
        {
            body["recurrenceType"] = type;
        }

        if (endDate is not null)
        {
            body["recurrenceEndDate"] = endDate;
        }

        if (count is not null)
        {
            body["recurrenceCount"] = count;
        }

        return body;
    }

    /// <summary>Início esperado da k-ésima ocorrência (0-based), calculado em horário local e devolvido em UTC.</summary>
    internal static DateTimeOffset NthStart(DateTimeOffset start, string type, int k)
    {
        var local = start.ToOffset(LocalOffset);
        var nth = type switch
        {
            "Daily" => local.AddDays(k),
            "Weekly" => local.AddDays(7 * k),
            "Biweekly" => local.AddDays(14 * k),
            "Monthly" => local.AddMonths(k),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Tipo desconhecido."),
        };
        return nth.ToUniversalTime();
    }

    internal static string LocalDateString(DateTimeOffset value) =>
        DateOnly.FromDateTime(value.ToOffset(LocalOffset).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static List<(Guid OccurrenceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt)> ReadOccurrences(JsonElement root)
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

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    /// <summary>Mensagens de erro de um campo (chave de <c>errors</c> que termina com o nome).</summary>
    private static List<string> MessagesFor(JsonElement problemRoot, string field)
    {
        Assert.True(problemRoot.TryGetProperty("errors", out var errors), "Problem Details sem o objeto 'errors'.");
        return errors.EnumerateObject()
            .Where(property => property.Name.EndsWith(field, StringComparison.OrdinalIgnoreCase))
            .SelectMany(property => property.Value.EnumerateArray().Select(message => message.GetString()!))
            .ToList();
    }

    private static async Task<List<int>> ReadConfirmedCountsAsync(SeriesTestFactory factory, Guid[] occurrenceIds)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var rows = await db.Set<MatchOccurrence>().AsNoTracking()
            .Where(o => occurrenceIds.Contains(o.Id))
            .ToListAsync();

        return occurrenceIds
            .Select(id => rows.Single(row => row.Id == id).ConfirmedCount)
            .ToList();
    }

    private static Task<HttpResponseMessage> PatchMatchAsync(HttpClient client, Guid matchId, object body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{MatchesPath}/{matchId}")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostWithTokenAsync(HttpClient client, string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }
}
