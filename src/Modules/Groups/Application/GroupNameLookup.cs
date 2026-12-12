using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Contracts.Groups;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

/// <summary>Implementação de <see cref="IGroupNameLookup"/> (spec 0024): uma consulta em lote, sem tracking.</summary>
public sealed class GroupNameLookup(DbContext dbContext) : IGroupNameLookup
{
    public async Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(
        IReadOnlyCollection<Guid> groupIds,
        CancellationToken cancellationToken)
    {
        var ids = groupIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await dbContext.Set<Group>()
            .AsNoTracking()
            .Where(group => ids.Contains(group.Id))
            .ToDictionaryAsync(group => group.Id, group => group.Name, cancellationToken);
    }
}
