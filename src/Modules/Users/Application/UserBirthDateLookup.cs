using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Implementação de <see cref="IUserBirthDateLookup"/> (spec 0010, R3). Lê só
/// <c>UserProfile.BirthDate</c>; depende só do <see cref="DbContext"/>
/// abstrato (ADR 0007), como <see cref="UserDisplayNameLookup"/>.
/// </summary>
public sealed class UserBirthDateLookup(DbContext dbContext) : IUserBirthDateLookup
{
    public async Task<DateOnly?> GetBirthDateAsync(Guid userId, CancellationToken cancellationToken) =>
        await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => profile.Id == userId)
            .Select(profile => profile.BirthDate)
            .FirstOrDefaultAsync(cancellationToken);
}
