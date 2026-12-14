using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Implementação de <see cref="IUserPhotoLookup"/> (spec 0034, R6/R10): uma consulta que lê só
/// <c>UserProfile.PhotoKey</c> e monta a URL por <see cref="UserPhotoUrlBuilder"/>.
/// </summary>
public sealed class UserPhotoLookup(DbContext dbContext, UserPhotoUrlBuilder photoUrlBuilder) : IUserPhotoLookup
{
    public async Task<IReadOnlyDictionary<Guid, string?>> GetPhotoUrlsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var distinctIds = userIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return new Dictionary<Guid, string?>();
        }

        var keys = await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => distinctIds.Contains(profile.Id))
            .Select(profile => new { profile.Id, profile.PhotoKey })
            .ToDictionaryAsync(profile => profile.Id, profile => profile.PhotoKey, cancellationToken);

        return distinctIds.ToDictionary(
            userId => userId,
            userId => keys.TryGetValue(userId, out var key) ? photoUrlBuilder.Build(key) : null);
    }
}
