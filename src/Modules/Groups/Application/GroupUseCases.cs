using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

public enum GroupOutcome
{
    Ok,
    InvalidName,
    LimitReached,
    GroupNotFound,
    NotCreator,
    CreatorCannotLeave,
    MemberNotFound,
}

public sealed record GroupResult<T>(GroupOutcome Outcome, T? Value = default)
{
    public static GroupResult<T> Of(GroupOutcome outcome) => new(outcome);

    public static GroupResult<T> Success(T value) => new(GroupOutcome.Ok, value);
}

public sealed record GroupSummary(Guid Id, string Name, bool IsCreator, int MemberCount);

public sealed record GroupMemberView(Guid MemberId, string DisplayName, GroupMemberRole Role, bool IsMe);

public sealed record GroupInvitationView(Guid MemberId, string DisplayName);

public sealed record GroupDetail(
    Guid Id,
    string Name,
    bool IsCreator,
    IReadOnlyList<GroupMemberView> Members,
    IReadOnlyList<GroupInvitationView> Invitations);

/// <summary>
/// Criar, listar, ver, excluir, sair e remover membro de grupos (spec 0024, ADR 0028). Concorrência (D7): toda
/// escrita num grupo existente abre uma transação e trava a linha do grupo (<c>FOR UPDATE</c>) antes de ler a
/// membership, o que torna exatas as checagens de papel e de "criador com outros membros" e serializa
/// exclusão, saída e remoção. O limite de grupos criados usa um advisory lock por criador (não há linha para
/// travar). Grupo inexistente, não membro e convidado recebem o mesmo "não encontrado" (R9).
/// </summary>
public sealed class GroupUseCases(
    DbContext dbContext,
    IUserDisplayNameLookup displayNames,
    TimeProvider timeProvider)
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 60;
    public const int MaxCreatedGroups = 10;
    public const int MaxMembers = 50;

    private const string MemberFallback = "Participante";

    public async Task<GroupResult<GroupSummary>> CreateAsync(Guid userId, string? name, CancellationToken cancellationToken)
    {
        var clean = NormalizeName(name);
        if (clean is null)
        {
            return GroupResult<GroupSummary>.Of(GroupOutcome.InvalidName);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Sem linha para travar antes de existir o grupo: advisory lock por criador serializa a contagem.
        var lockKey = $"groups:create:{userId}";
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))",
            cancellationToken);

        var created = await dbContext.Set<Group>().CountAsync(group => group.CreatorId == userId, cancellationToken);
        if (created >= MaxCreatedGroups)
        {
            return GroupResult<GroupSummary>.Of(GroupOutcome.LimitReached);
        }

        var now = timeProvider.GetUtcNow();
        var group = new Group { Id = Guid.NewGuid(), Name = clean, CreatorId = userId, CreatedAt = now };
        dbContext.Set<Group>().Add(group);
        dbContext.Set<GroupMember>().Add(new GroupMember
        {
            Id = Guid.NewGuid(),
            GroupId = group.Id,
            UserId = userId,
            Role = GroupMemberRole.Creator,
            Status = GroupMemberStatus.Member,
            InvitedAt = now,
            JoinedAt = now,
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return GroupResult<GroupSummary>.Success(new GroupSummary(group.Id, group.Name, true, 1));
    }

    public async Task<IReadOnlyList<GroupSummary>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var mine = await dbContext.Set<GroupMember>()
            .AsNoTracking()
            .Where(member => member.UserId == userId && member.Status == GroupMemberStatus.Member)
            .Select(member => member.GroupId)
            .ToListAsync(cancellationToken);
        if (mine.Count == 0)
        {
            return [];
        }

        var groups = await dbContext.Set<Group>()
            .AsNoTracking()
            .Where(group => mine.Contains(group.Id))
            .ToListAsync(cancellationToken);
        var counts = await dbContext.Set<GroupMember>()
            .AsNoTracking()
            .Where(member => mine.Contains(member.GroupId) && member.Status == GroupMemberStatus.Member)
            .GroupBy(member => member.GroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.GroupId, x => x.Count, cancellationToken);

        return groups
            .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(group => group.Id)
            .Select(group => new GroupSummary(group.Id, group.Name, group.CreatorId == userId, counts.GetValueOrDefault(group.Id)))
            .ToList();
    }

    public async Task<GroupResult<GroupDetail>> GetAsync(Guid userId, Guid groupId, CancellationToken cancellationToken)
    {
        var group = await dbContext.Set<Group>().AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId, cancellationToken);
        var rows = group is null
            ? []
            : await dbContext.Set<GroupMember>().AsNoTracking().Where(m => m.GroupId == groupId).ToListAsync(cancellationToken);
        if (group is null || !rows.Any(m => m.UserId == userId && m.Status == GroupMemberStatus.Member))
        {
            return GroupResult<GroupDetail>.Of(GroupOutcome.GroupNotFound);
        }

        var isCreator = group.CreatorId == userId;
        var names = await displayNames.GetDisplayNamesAsync(rows.Select(m => m.UserId).ToList(), cancellationToken);
        string NameOf(GroupMember member) => names.GetValueOrDefault(member.UserId) is { Length: > 0 } name ? name : MemberFallback;

        var members = rows
            .Where(m => m.Status == GroupMemberStatus.Member)
            .OrderByDescending(m => m.Role == GroupMemberRole.Creator)
            .ThenBy(m => m.JoinedAt)
            .ThenBy(m => m.Id)
            .Select(m => new GroupMemberView(m.Id, NameOf(m), m.Role, m.UserId == userId))
            .ToList();
        var invitations = isCreator
            ? rows
                .Where(m => m.Status == GroupMemberStatus.Invited)
                .OrderBy(m => m.InvitedAt)
                .ThenBy(m => m.Id)
                .Select(m => new GroupInvitationView(m.Id, NameOf(m)))
                .ToList()
            : [];

        return GroupResult<GroupDetail>.Success(new GroupDetail(group.Id, group.Name, isCreator, members, invitations));
    }

    public Task<GroupResult<bool>> DeleteAsync(Guid userId, Guid groupId, CancellationToken cancellationToken) =>
        InGroupAsync(userId, groupId, requireCreator: true, async (_, _, _) =>
        {
            await DeleteGroupAsync(groupId, cancellationToken);
            return GroupOutcome.Ok;
        }, cancellationToken);

    public Task<GroupResult<bool>> LeaveAsync(Guid userId, Guid groupId, CancellationToken cancellationToken) =>
        InGroupAsync(userId, groupId, requireCreator: false, async (group, me, rows) =>
        {
            if (group.CreatorId != userId)
            {
                await dbContext.Set<GroupMember>().Where(m => m.Id == me.Id).ExecuteDeleteAsync(cancellationToken);
                return GroupOutcome.Ok;
            }

            // Criador: não deixa o grupo órfão (R6); sozinho, sair equivale a excluir (decisão de Bruno).
            var others = rows.Count(m => m.Status == GroupMemberStatus.Member && m.UserId != userId);
            if (others > 0)
            {
                return GroupOutcome.CreatorCannotLeave;
            }

            await DeleteGroupAsync(groupId, cancellationToken);
            return GroupOutcome.Ok;
        }, cancellationToken);

    public Task<GroupResult<bool>> RemoveMemberAsync(Guid userId, Guid groupId, Guid memberId, CancellationToken cancellationToken) =>
        InGroupAsync(userId, groupId, requireCreator: true, async (_, _, rows) =>
        {
            var target = rows.FirstOrDefault(m => m.Id == memberId && m.Status == GroupMemberStatus.Member);
            if (target is null)
            {
                return GroupOutcome.MemberNotFound;
            }

            if (target.UserId == userId)
            {
                return GroupOutcome.CreatorCannotLeave;
            }

            // Condicional ao status: se mudou entre a leitura e agora (não muda, o grupo está travado), seria 0 linhas.
            var removed = await dbContext.Set<GroupMember>()
                .Where(m => m.Id == memberId && m.Status == GroupMemberStatus.Member)
                .ExecuteDeleteAsync(cancellationToken);
            return removed == 1 ? GroupOutcome.Ok : GroupOutcome.MemberNotFound;
        }, cancellationToken);

    /// <summary>
    /// Transação + trava do grupo + checagem de papel (404 antes de 403). O delegado roda com o grupo travado e as
    /// linhas de membership lidas depois da trava.
    /// </summary>
    private async Task<GroupResult<bool>> InGroupAsync(
        Guid userId,
        Guid groupId,
        bool requireCreator,
        Func<Group, GroupMember, List<GroupMember>, Task<GroupOutcome>> action,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var locked = await dbContext.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Groups" WHERE "Id" = {groupId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return GroupResult<bool>.Of(GroupOutcome.GroupNotFound);
        }

        var group = await dbContext.Set<Group>().AsNoTracking().SingleAsync(g => g.Id == groupId, cancellationToken);
        var rows = await dbContext.Set<GroupMember>().AsNoTracking().Where(m => m.GroupId == groupId).ToListAsync(cancellationToken);
        var me = rows.FirstOrDefault(m => m.UserId == userId && m.Status == GroupMemberStatus.Member);
        if (me is null)
        {
            return GroupResult<bool>.Of(GroupOutcome.GroupNotFound);
        }

        if (requireCreator && group.CreatorId != userId)
        {
            return GroupResult<bool>.Of(GroupOutcome.NotCreator);
        }

        var outcome = await action(group, me, rows);
        if (outcome != GroupOutcome.Ok)
        {
            return GroupResult<bool>.Of(outcome);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return GroupResult<bool>.Success(true);
    }

    private Task DeleteGroupAsync(Guid groupId, CancellationToken cancellationToken) =>
        dbContext.Set<Group>().Where(group => group.Id == groupId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>Trim e espaços internos colapsados; <c>null</c> se fora de 2–60 caracteres ou com caractere de controle.</summary>
    internal static string? NormalizeName(string? name)
    {
        if (name is null || name.Any(char.IsControl))
        {
            return null;
        }

        var clean = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is >= NameMinLength and <= NameMaxLength ? clean : null;
    }
}
