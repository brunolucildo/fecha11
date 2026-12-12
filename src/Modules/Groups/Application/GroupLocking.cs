using Fecha11.Modules.Groups.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

/// <summary>
/// Transação com a linha do grupo travada (<c>FOR UPDATE</c>) antes de qualquer leitura de membership (ADR 0028,
/// D7). O delegado devolve o resultado; só um resultado de sucesso grava e confirma, qualquer outro desfaz.
/// Grupo inexistente (inclusive excluído em paralelo) → <see cref="GroupOutcome.GroupNotFound"/>.
/// </summary>
internal static class GroupLocking
{
    public static async Task<GroupResult<T>> RunAsync<T>(
        DbContext dbContext,
        Guid groupId,
        Func<Group, List<GroupMember>, Task<GroupResult<T>>> action,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var locked = await dbContext.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Groups" WHERE "Id" = {groupId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return GroupResult<T>.Of(GroupOutcome.GroupNotFound);
        }

        var group = await dbContext.Set<Group>().AsNoTracking().SingleAsync(g => g.Id == groupId, cancellationToken);
        var rows = await dbContext.Set<GroupMember>().AsNoTracking().Where(m => m.GroupId == groupId).ToListAsync(cancellationToken);

        var result = await action(group, rows);
        if (result.Outcome != GroupOutcome.Ok)
        {
            return result;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
