using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Implementação de <see cref="IUserProfileInitializer"/> (ADR 0008). Depende
/// só do <see cref="DbContext"/> abstrato do EF Core — nunca do
/// <c>Fecha11DbContext</c> concreto, que este módulo não pode referenciar
/// (ADR 0007). O host registra o <see cref="DbContext"/> concreto também
/// pelo tipo abstrato, para que módulos possam depender dele sem conhecer o
/// host (ver <c>Program.cs</c>).
/// </summary>
public sealed class UserProfileInitializer(DbContext dbContext) : IUserProfileInitializer
{
    public async Task CreateInitialProfileAsync(Guid userId, string fullName, CancellationToken cancellationToken)
    {
        var profiles = dbContext.Set<UserProfile>();

        var alreadyExists = await profiles.AnyAsync(profile => profile.Id == userId, cancellationToken);
        if (alreadyExists)
        {
            return;
        }

        profiles.Add(new UserProfile { Id = userId, FullName = fullName });

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
