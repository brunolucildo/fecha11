using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Contracts.Groups;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

/// <summary>
/// Implementação de <see cref="IGroupMembersLookup"/> (spec 0025). Sem trava: quem sai do grupo durante um
/// convite de grupo a uma partida ainda pode receber a reserva (aceito, ADR 0029).
/// </summary>
public sealed class GroupMembersLookup(DbContext dbContext) : IGroupMembersLookup
{
    public async Task<IReadOnlyList<GroupMemberRef>?> GetInvitableMembersAsync(
        Guid groupId,
        Guid callerUserId,
        CancellationToken cancellationToken)
    {
        var members = await dbContext.Set<GroupMember>()
            .AsNoTracking()
            .Where(member => member.GroupId == groupId && member.Status == GroupMemberStatus.Member)
            .OrderBy(member => member.JoinedAt)
            .ThenBy(member => member.Id)
            .Select(member => new GroupMemberRef(member.Id, member.UserId))
            .ToListAsync(cancellationToken);

        if (!members.Any(member => member.UserId == callerUserId))
        {
            return null;
        }

        return members.Where(member => member.UserId != callerUserId).ToList();
    }
}
