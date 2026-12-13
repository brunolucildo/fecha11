using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.MatchRecurrenceCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Spec 0033 (fatia 2, R5/R6): criação com <c>prefilledSlots</c> (total com o organizador) grava
/// <c>ExternalConfirmedCount = prefilledSlots - 1</c> em todas as ocorrências. Unidade da
/// validação mais integração via <c>POST /api/v1/matches</c> contra Postgres real.
/// </summary>
public sealed class MatchPrefilledSlotsCreationTests
{
    [Theory]
    [InlineData(null, 15, 0)]
    [InlineData(1, 15, 0)]
    [InlineData(8, 15, 0)]
    [InlineData(15, 15, 0)]
    [InlineData(0, 15, 1)]
    [InlineData(-1, 15, 1)]
    [InlineData(16, 15, 1)]
    public void Validation_accepts_only_one_through_capacity_and_absent(int? slots, int capacity, int expectedErrors)
    {
        var errors = MatchFieldValidation.ValidatePrefilledSlots(slots, capacity).ToList();

        Assert.Equal(expectedErrors, errors.Count);
        Assert.All(errors, e => Assert.Equal("PrefilledSlots", e.Field));
    }

    [Fact]
    public void Validation_with_invalid_capacity_still_rejects_non_positive_slots_only()
    {
        Assert.Single(MatchFieldValidation.ValidatePrefilledSlots(0, 0));
        Assert.Empty(MatchFieldValidation.ValidatePrefilledSlots(5, 0));
    }

    [Fact]
    public async Task Single_match_with_eight_of_fifteen_records_seven_external_and_organizer_confirmed()
    {
        var email = UniqueEmail("prefilled-single");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = ValidBody();
            body["totalCapacity"] = 15;
            body["minimumPlayers"] = 6;
            body["prefilledSlots"] = 8;

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var occurrences = await LoadOccurrencesAsync(factory, organizerId);
            var occurrence = Assert.Single(occurrences);
            Assert.Equal(7, occurrence.ExternalConfirmedCount);
            Assert.Equal(1, occurrence.ConfirmedCount);
            Assert.Equal(15, occurrence.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Weekly_series_of_four_applies_the_same_external_count_to_every_date()
    {
        var email = UniqueEmail("prefilled-series");
        await using var factory = new SeriesTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = SeriesBody("Weekly", count: 4);
            body["totalCapacity"] = 15;
            body["prefilledSlots"] = 8;

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var occurrences = await LoadOccurrencesAsync(factory, organizerId);
            Assert.Equal(4, occurrences.Count);
            Assert.All(occurrences, o =>
            {
                Assert.Equal(7, o.ExternalConfirmedCount);
                Assert.Equal(1, o.ConfirmedCount);
            });
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Absent_prefilled_slots_records_zero_external()
    {
        var email = UniqueEmail("prefilled-absent");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostMatchAsync(client, ValidBody(), token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var occurrence = Assert.Single(await LoadOccurrencesAsync(factory, organizerId));
            Assert.Equal(0, occurrence.ExternalConfirmedCount);
            Assert.Equal(1, occurrence.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Prefilled_slots_equal_to_capacity_is_accepted_with_no_open_slots()
    {
        var email = UniqueEmail("prefilled-full");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = ValidBody();
            body["totalCapacity"] = 15;
            body["prefilledSlots"] = 15;

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var occurrence = Assert.Single(await LoadOccurrencesAsync(factory, organizerId));
            Assert.Equal(14, occurrence.ExternalConfirmedCount);
            Assert.Equal(1, occurrence.ConfirmedCount);
            Assert.Equal(0, occurrence.TotalCapacity - occurrence.ConfirmedCount - occurrence.ExternalConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(-1)]
    public async Task Out_of_range_prefilled_slots_returns_400_and_persists_nothing(int prefilledSlots)
    {
        var email = UniqueEmail("prefilled-invalid");
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var body = ValidBody();
            body["totalCapacity"] = 15;
            body["prefilledSlots"] = prefilledSlots;

            using var response = await PostMatchAsync(client, body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertErrorForField(problem.RootElement, "prefilledSlots");
            await AssertNoMatchPersistedAsync(factory, organizerId);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    private static async Task<List<MatchOccurrence>> LoadOccurrencesAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory,
        Guid organizerId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking()
            .Where(o => db.Set<Match>().Any(m => m.Id == o.MatchId && m.OrganizerId == organizerId))
            .OrderBy(o => o.StartsAt)
            .ToListAsync();
    }
}
