using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Implementação de <see cref="IUserDisplayNameLookup"/> (plano 0009, ADR
/// 0012). Lê só <c>UserProfile.FullName</c> e formata com
/// <see cref="DisplayNameFormatter"/>; nunca expõe outro dado do perfil.
/// Depende só do <see cref="DbContext"/> abstrato (ADR 0007), como
/// <see cref="UserProfileInitializer"/>.
/// </summary>
public sealed class UserDisplayNameLookup(DbContext dbContext) : IUserDisplayNameLookup
{
    public async Task<string?> GetDisplayNameAsync(Guid userId, CancellationToken cancellationToken)
    {
        var fullName = await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => profile.Id == userId)
            .Select(profile => profile.FullName)
            .FirstOrDefaultAsync(cancellationToken);

        return string.IsNullOrWhiteSpace(fullName)
            ? null
            : DisplayNameFormatter.Format(fullName);
    }

    public async Task<IReadOnlyDictionary<Guid, string?>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var distinctIds = userIds.Distinct().ToList();

        var profiles = await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => distinctIds.Contains(profile.Id))
            .Select(profile => new { profile.Id, profile.FullName })
            .ToListAsync(cancellationToken);

        var fullNames = profiles.ToDictionary(profile => profile.Id, profile => profile.FullName);

        return distinctIds.ToDictionary(
            userId => userId,
            userId => fullNames.TryGetValue(userId, out var fullName) && !string.IsNullOrWhiteSpace(fullName)
                ? DisplayNameFormatter.Format(fullName)
                : null);
    }
}
