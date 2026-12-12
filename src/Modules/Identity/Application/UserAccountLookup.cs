using Fecha11.Modules.Identity.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>
/// Implementação de <see cref="IUserIdByEmailLookup"/> e <see cref="IUserVerificationLookup"/> (spec 0024).
/// Leitura sem tracking; o e-mail é só critério de busca, nunca devolvido.
/// </summary>
public sealed class UserAccountLookup(DbContext dbContext) : IUserIdByEmailLookup, IUserVerificationLookup
{
    public async Task<Guid?> FindVerifiedIdAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToUpperInvariant();

        var id = await dbContext.Set<ApplicationUser>()
            .AsNoTracking()
            .Where(user => user.NormalizedEmail == normalized && user.EmailConfirmed)
            .Select(user => (Guid?)user.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return id;
    }

    public async Task<IReadOnlySet<Guid>> GetVerifiedAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var verified = await dbContext.Set<ApplicationUser>()
            .AsNoTracking()
            .Where(user => ids.Contains(user.Id) && user.EmailConfirmed)
            .Select(user => user.Id)
            .ToListAsync(cancellationToken);

        return verified.ToHashSet();
    }
}
