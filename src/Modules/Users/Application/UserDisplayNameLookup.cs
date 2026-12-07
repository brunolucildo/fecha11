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
}
