using System.Net;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Reservations.Application;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Limites de <c>page</c> na listagem de solicitações/participantes (spec 0011).
/// <c>page</c> é limitado a <see cref="ListReservationsUseCase.MaxPage"/> (10.000)
/// para evitar overflow de <c>(page - 1) * pageSize</c>.
/// </summary>
public sealed class ListReservationsPageLimitTests
{
    [Fact]
    public async Task Huge_and_above_max_page_return_200_with_empty_items_and_clamped_page()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("lr-maxpage");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            foreach (var page in new[] { int.MaxValue, 10_001, ListReservationsUseCase.MaxPage })
            {
                var (status, raw) = await ListReservationsTestSupport.GetListAsync(
                    client, fixture.MatchId, fixture.OccurrenceId, $"page={page}", organizerToken);

                Assert.True(status == HttpStatusCode.OK, $"page={page} deveria ser 200, veio {(int)status}: {raw}");
                Assert.Empty(ListReservationsTestSupport.ParseItems(raw));
                var paging = ListReservationsTestSupport.ParsePaging(raw);
                Assert.False(paging.HasNextPage);
                Assert.Equal(Math.Min(page, ListReservationsUseCase.MaxPage), paging.Page);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Zero_and_negative_page_are_normalized_to_first_page()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("lr-minpage");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3);

            foreach (var query in new[] { "page=0", "page=-1", "page=-2147483648" })
            {
                var (status, raw) = await ListReservationsTestSupport.GetListAsync(
                    client, fixture.MatchId, fixture.OccurrenceId, query, organizerToken);

                Assert.True(status == HttpStatusCode.OK, $"{query} deveria ser 200, veio {(int)status}: {raw}");
                var paging = ListReservationsTestSupport.ParsePaging(raw);
                Assert.Equal((1, 20), (paging.Page, paging.PageSize));
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }
}
