using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Implementação de <see cref="IUserIdsByFullNameLookup"/> (spec 0024): igualdade exata do nome completo, sem
/// diferenciar maiúsculas e diferenciando acentos. Nunca devolve o nome nem outro dado do perfil, só ids.
/// </summary>
public sealed class UserFullNameLookup(DbContext dbContext) : IUserIdsByFullNameLookup
{
    public async Task<IReadOnlyList<Guid>> FindIdsAsync(string fullName, int take, CancellationToken cancellationToken)
    {
        var normalized = string.Join(' ', fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return [];
        }

        return await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(profile => profile.FullName.ToLower() == normalized)
            .OrderBy(profile => profile.Id)
            .Select(profile => profile.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }
}
