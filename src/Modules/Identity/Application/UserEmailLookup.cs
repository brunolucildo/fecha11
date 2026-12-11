using Fecha11.Modules.Identity.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>
/// Implementação de <see cref="IUserEmailLookup"/> (spec 0019). "Entregável" é
/// <c>Email != null</c> e <c>EmailConfirmed</c>. Leitura em lote, sem tracking;
/// depende só do <see cref="DbContext"/> abstrato (ADR 0007).
/// </summary>
public sealed class UserEmailLookup(DbContext dbContext) : IUserEmailLookup
{
    public async Task<IReadOnlyDictionary<Guid, string?>> GetDeliverableEmailsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var distinctIds = userIds.Distinct().ToList();

        var emails = await dbContext.Set<ApplicationUser>()
            .AsNoTracking()
            .Where(user => distinctIds.Contains(user.Id) && user.EmailConfirmed && user.Email != null)
            .Select(user => new { user.Id, user.Email })
            .ToListAsync(cancellationToken);

        var emailById = emails.ToDictionary(user => user.Id, user => user.Email);

        return distinctIds.ToDictionary(
            userId => userId,
            userId => emailById.GetValueOrDefault(userId));
    }
}
