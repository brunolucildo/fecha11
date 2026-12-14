using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// <c>IUserPhotoLookup.GetPhotoUrlsAsync</c> em lote (spec 0034, fatia 3), contra Postgres real,
/// resolvido pelo contêiner da aplicação (Development: base pública de dev configurada).
/// </summary>
public sealed class UserPhotoLookupTests
{
    internal static async Task SetPhotoKeyAsync(WebApplicationFactory<Program> factory, Guid userId, string? key)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<UserProfile>()
            .Where(profile => profile.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(profile => profile.PhotoKey, key));
    }

    [Fact]
    public async Task Batch_returns_a_url_for_users_with_a_photo_and_null_for_the_rest()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var withPhotoEmail = UniqueEmail("upl-with");
        var withoutPhotoEmail = UniqueEmail("upl-without");
        var bare = new List<(Guid Id, string Email)>();

        try
        {
            var (withPhotoId, _) = await CreateVerifiedUserAsync(factory, client, withPhotoEmail);
            var (withoutPhotoId, _) = await CreateVerifiedUserAsync(factory, client, withoutPhotoEmail);
            bare = await ListReservationsTestSupport.InsertBareUsersAsync(factory, "uplbare", 1);
            var bareId = bare[0].Id;
            var unknownId = Guid.NewGuid();
            var key = $"avatars/{Guid.NewGuid()}.jpg";
            await SetPhotoKeyAsync(factory, withPhotoId, key);

            using var scope = factory.Services.CreateScope();
            var lookup = scope.ServiceProvider.GetRequiredService<IUserPhotoLookup>();

            var result = await lookup.GetPhotoUrlsAsync(
                new[] { withPhotoId, withPhotoId, withoutPhotoId, bareId, unknownId },
                CancellationToken.None);

            Assert.Equal(4, result.Count);
            Assert.EndsWith("/" + key, result[withPhotoId]);
            Assert.DoesNotContain(withPhotoId.ToString(), result[withPhotoId]);
            Assert.Null(result[withoutPhotoId]);
            Assert.Null(result[bareId]);
            Assert.Null(result[unknownId]);
        }
        finally
        {
            await CleanupAsync(factory, withPhotoEmail);
            await CleanupAsync(factory, withoutPhotoEmail);
            await RegistrationTestCleanup.DeleteUsersAsync(factory, bare.Select(b => b.Email).ToArray());
        }
    }

    [Fact]
    public async Task Empty_collection_returns_empty_dictionary_without_error()
    {
        await using var factory = new MatchTestFactory();
        using var scope = factory.Services.CreateScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IUserPhotoLookup>();

        var result = await lookup.GetPhotoUrlsAsync(Array.Empty<Guid>(), CancellationToken.None);

        Assert.Empty(result);
    }
}
