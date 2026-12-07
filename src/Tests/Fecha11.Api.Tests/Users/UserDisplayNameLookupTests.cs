using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Shared.Contracts.Users;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// <c>IUserDisplayNameLookup.GetDisplayNamesAsync</c> em lote (spec 0011, fatia 2),
/// contra Postgres real, resolvido pelo contêiner da aplicação.
/// </summary>
public sealed class UserDisplayNameLookupTests
{
    [Fact]
    public async Task Batch_returns_one_entry_per_distinct_id_with_formatted_name_or_null()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var namedEmail = UniqueEmail("udn-named");
        var blankEmail = UniqueEmail("udn-blank");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (namedId, _) = await CreateVerifiedUserAsync(factory, client, namedEmail);
            var (blankId, _) = await CreateVerifiedUserAsync(factory, client, blankEmail);
            bare = await ListReservationsTestSupport.InsertBareUsersAsync(factory, "udnbare", 1);
            var bareId = bare[0].Id;
            var unknownId = Guid.NewGuid();
            await ListReservationsTestSupport.SetFullNameAsync(factory, namedId, "Rafa Mendes");
            await ListReservationsTestSupport.SetFullNameAsync(factory, blankId, "   ");

            using var scope = factory.Services.CreateScope();
            var lookup = scope.ServiceProvider.GetRequiredService<IUserDisplayNameLookup>();

            // Ids duplicados (namedId 2x) e um id sem perfil e um id inexistente.
            var result = await lookup.GetDisplayNamesAsync(
                new[] { namedId, namedId, blankId, bareId, unknownId },
                CancellationToken.None);

            Assert.Equal(4, result.Count);
            Assert.Equal("Rafa M.", result[namedId]);
            Assert.Null(result[blankId]);
            Assert.Null(result[bareId]);
            Assert.Null(result[unknownId]);
        }
        finally
        {
            await CleanupAsync(factory, namedEmail);
            await CleanupAsync(factory, blankEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    [Fact]
    public async Task Empty_collection_returns_empty_dictionary_without_error()
    {
        await using var factory = new MatchTestFactory();
        using var scope = factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IUserDisplayNameLookup>();

        var result = await lookup.GetDisplayNamesAsync(Array.Empty<Guid>(), CancellationToken.None);

        Assert.Empty(result);
    }
}
