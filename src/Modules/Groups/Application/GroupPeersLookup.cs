using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Contracts.Groups;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

/// <summary>Implementação de <see cref="IGroupPeersLookup"/> (spec 0025): uma consulta (self-join), sem tracking.</summary>
public sealed class GroupPeersLookup(DbContext dbContext) : IGroupPeersLookup
{
    public async Task<IReadOnlySet<Guid>> GetPeerIdsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var members = dbContext.Set<GroupMember>().AsNoTracking().Where(member => member.Status == GroupMemberStatus.Member);

        var peers = await members
            .Where(mine => mine.UserId == userId)
            .Join(members, mine => mine.GroupId, other => other.GroupId, (mine, other) => other.UserId)
            .Where(peer => peer != userId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return peers.ToHashSet();
    }
}
