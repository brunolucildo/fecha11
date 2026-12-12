using Fecha11.Modules.Identity.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Implementação de <see cref="IUserExistenceLookup"/> (spec 0022): uma consulta, sem tracking.</summary>
public sealed class UserExistenceLookup(DbContext dbContext) : IUserExistenceLookup
{
    public Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<ApplicationUser>().AsNoTracking().AnyAsync(user => user.Id == userId, cancellationToken);
}
