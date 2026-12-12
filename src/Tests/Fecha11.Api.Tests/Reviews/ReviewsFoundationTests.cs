using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reviews.Domain;
using Fecha11.Modules.Reviews.Infrastructure;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reviews;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Reviews.ReviewsTestSupport;

namespace Fecha11.Api.Tests.Reviews;

/// <summary>
/// Fundação do módulo Reviews (spec 0021, fatia 1): tabela, unicidade por
/// (ocorrência, autor), check da nota, FKs Restrict, <c>EndsAt</c> no resumo de
/// ocorrência e a agregação <see cref="IOrganizerRatingLookup"/>.
/// </summary>
public sealed class ReviewsFoundationTests
{
    private const string Prefix = "rev-fnd";

    [Fact]
    public async Task Unique_index_allows_one_review_per_occurrence_and_author()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-u-org");
        var emailAuthor = UniqueEmail($"{Prefix}-u-aut");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (authorId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailAuthor);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5);
            await InsertReviewAsync(factory, fixture.OccurrenceId, authorId, orgId);

            var exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => InsertReviewAsync(factory, fixture.OccurrenceId, authorId, orgId, rating: 3));

            var inner = Assert.IsType<PostgresException>(exception.InnerException);
            Assert.Equal("23505", inner.SqlState);
            Assert.Equal(ReviewConfiguration.UniqueIndexName, inner.ConstraintName);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailAuthor);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task Rating_outside_one_to_five_is_rejected_by_the_check_constraint(short rating)
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-c-org{rating}");
        var emailAuthor = UniqueEmail($"{Prefix}-c-aut{rating}");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (authorId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailAuthor);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5);

            var exception = await Assert.ThrowsAsync<DbUpdateException>(
                () => InsertReviewAsync(factory, fixture.OccurrenceId, authorId, orgId, rating: rating));

            var inner = Assert.IsType<PostgresException>(exception.InnerException);
            Assert.Equal("23514", inner.SqlState);
            Assert.Equal(ReviewConfiguration.RatingCheckName, inner.ConstraintName);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailAuthor);
        }
    }

    [Fact]
    public async Task Foreign_keys_reject_unknown_author_organizer_and_occurrence()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-fk-org");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5);

            foreach (var (occurrenceId, authorId, organizerId) in new[]
            {
                (fixture.OccurrenceId, Guid.NewGuid(), orgId),
                (fixture.OccurrenceId, orgId, Guid.NewGuid()),
                (Guid.NewGuid(), orgId, orgId),
            })
            {
                var exception = await Assert.ThrowsAsync<DbUpdateException>(
                    () => InsertReviewAsync(factory, occurrenceId, authorId, organizerId));
                Assert.Equal("23503", Assert.IsType<PostgresException>(exception.InnerException).SqlState);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    [Fact]
    public async Task Occurrence_summary_exposes_the_occurrence_end()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-end-org");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5);

            using var scope = factory.Services.CreateScope();
            var summaries = await scope.ServiceProvider.GetRequiredService<IOccurrenceSummaryLookup>()
                .GetAsync([fixture.OccurrenceId], CancellationToken.None);
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == fixture.OccurrenceId);

            Assert.Equal(occurrence.EndsAt, summaries[fixture.OccurrenceId].EndsAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
        }
    }

    [Fact]
    public async Task Organizer_rating_lookup_groups_rounds_and_omits_organizers_without_reviews()
    {
        await using var factory = new ReviewsTestFactory();
        using var client = factory.CreateClient();
        var emails = new[] { "org-a", "org-b", "org-c", "au1", "au2", "au3" }
            .Select(name => UniqueEmail($"{Prefix}-{name}")).ToArray();

        try
        {
            var ids = new List<Guid>();
            foreach (var email in emails)
            {
                ids.Add((await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email)).Item1);
            }

            var (orgA, orgB, orgC) = (ids[0], ids[1], ids[2]);
            var occA = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgA, totalCapacity: 5);
            var occA2 = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgA, totalCapacity: 5);
            var occB = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgB, totalCapacity: 5);

            // orgA: 5, 4, 4 -> 4,33 -> 4,3 ; orgB: 5, 4 -> 4,5 (AwayFromZero) ; orgC: nenhuma.
            await InsertReviewAsync(factory, occA.OccurrenceId, ids[3], orgA, rating: 5);
            await InsertReviewAsync(factory, occA.OccurrenceId, ids[4], orgA, rating: 4);
            await InsertReviewAsync(factory, occA2.OccurrenceId, ids[3], orgA, rating: 4);
            await InsertReviewAsync(factory, occB.OccurrenceId, ids[3], orgB, rating: 5);
            await InsertReviewAsync(factory, occB.OccurrenceId, ids[4], orgB, rating: 4);

            using var scope = factory.Services.CreateScope();
            var lookup = scope.ServiceProvider.GetRequiredService<IOrganizerRatingLookup>();

            var result = await lookup.GetAsync([orgA, orgB, orgC, orgA], CancellationToken.None);

            Assert.Equal(new OrganizerRating(4.3m, 3), result[orgA]);
            Assert.Equal(new OrganizerRating(4.5m, 2), result[orgB]);
            Assert.False(result.ContainsKey(orgC));
            Assert.Empty(await lookup.GetAsync([], CancellationToken.None));
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }
}
