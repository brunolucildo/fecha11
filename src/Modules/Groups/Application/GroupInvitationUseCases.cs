using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Groups.Application;

public sealed record InvitationCreated(Guid MemberId, string DisplayName);

public sealed record PendingInvitation(Guid GroupId, string GroupName, string CreatorDisplayName, DateTimeOffset InvitedAt);

/// <summary>
/// Convidar (por e-mail ou nome completo exatos), cancelar, aceitar, recusar e listar convites (spec 0024,
/// ADR 0028). Só o criador convida e cancela. A busca roda <b>depois</b> da checagem de papel e com o grupo
/// travado (quem não é criador nunca sonda contas) e só encontra conta com e-mail confirmado; a resposta traz
/// apenas o nome de exibição (nunca e-mail nem <c>userId</c>). O <c>query</c> não é logado nem ecoado.
/// </summary>
public sealed class GroupInvitationUseCases(
    DbContext dbContext,
    IUserIdByEmailLookup emailLookup,
    IUserIdsByFullNameLookup nameLookup,
    IUserVerificationLookup verificationLookup,
    IUserDisplayNameLookup displayNames,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public const int MaxQueryLength = 254;
    private const int NameCandidateLimit = 20;
    private const string Fallback = "Participante";

    public Task<GroupResult<InvitationCreated>> InviteAsync(Guid userId, Guid groupId, string? query, CancellationToken cancellationToken) =>
        GroupLocking.RunAsync<InvitationCreated>(dbContext, groupId, async (group, rows) =>
        {
            if (!rows.Any(m => m.UserId == userId && m.Status == GroupMemberStatus.Member))
            {
                return GroupResult<InvitationCreated>.Of(GroupOutcome.GroupNotFound);
            }

            if (group.CreatorId != userId)
            {
                return GroupResult<InvitationCreated>.Of(GroupOutcome.NotCreator);
            }

            var clean = NormalizeQuery(query);
            if (clean is null)
            {
                return GroupResult<InvitationCreated>.Of(GroupOutcome.InvalidQuery);
            }

            var (targetId, failure) = await ResolveAsync(userId, clean, cancellationToken);
            if (targetId is not { } target)
            {
                return GroupResult<InvitationCreated>.Of(failure);
            }

            var existing = rows.FirstOrDefault(m => m.UserId == target);
            if (existing is not null)
            {
                return GroupResult<InvitationCreated>.Of(
                    existing.Status == GroupMemberStatus.Member ? GroupOutcome.AlreadyMember : GroupOutcome.AlreadyInvited);
            }

            if (rows.Count >= GroupUseCases.MaxMembers)
            {
                return GroupResult<InvitationCreated>.Of(GroupOutcome.GroupFull);
            }

            var member = new GroupMember
            {
                Id = Guid.NewGuid(),
                GroupId = groupId,
                UserId = target,
                Role = GroupMemberRole.Member,
                Status = GroupMemberStatus.Invited,
                InvitedAt = timeProvider.GetUtcNow(),
            };
            dbContext.Set<GroupMember>().Add(member);

            // Um aviso por (grupo, convidado): reconvidar depois de cancelar/recusar não notifica de novo (ADR 0028).
            notificationPublisher.Publish(new NotificationRequest(
                NotificationTypes.GroupInvited,
                target,
                userId,
                null,
                null,
                new Dictionary<string, string> { [NotificationDataKeys.GroupId] = groupId.ToString() },
                $"group-invite:{groupId}:{target}"));

            var names = await displayNames.GetDisplayNamesAsync([target], cancellationToken);
            var name = names.GetValueOrDefault(target) is { Length: > 0 } display ? display : Fallback;
            return GroupResult<InvitationCreated>.Success(new InvitationCreated(member.Id, name));
        }, cancellationToken);

    public Task<GroupResult<bool>> CancelAsync(Guid userId, Guid groupId, Guid memberId, CancellationToken cancellationToken) =>
        GroupLocking.RunAsync<bool>(dbContext, groupId, async (group, rows) =>
        {
            if (!rows.Any(m => m.UserId == userId && m.Status == GroupMemberStatus.Member))
            {
                return GroupResult<bool>.Of(GroupOutcome.GroupNotFound);
            }

            if (group.CreatorId != userId)
            {
                return GroupResult<bool>.Of(GroupOutcome.NotCreator);
            }

            var removed = await dbContext.Set<GroupMember>()
                .Where(m => m.Id == memberId && m.GroupId == groupId && m.Status == GroupMemberStatus.Invited)
                .ExecuteDeleteAsync(cancellationToken);
            return removed == 1 ? GroupResult<bool>.Success(true) : GroupResult<bool>.Of(GroupOutcome.InvitationNotFound);
        }, cancellationToken);

    public Task<GroupResult<bool>> AcceptAsync(Guid userId, Guid groupId, CancellationToken cancellationToken) =>
        RespondAsync(userId, groupId, accept: true, cancellationToken);

    public Task<GroupResult<bool>> DeclineAsync(Guid userId, Guid groupId, CancellationToken cancellationToken) =>
        RespondAsync(userId, groupId, accept: false, cancellationToken);

    public async Task<IReadOnlyList<PendingInvitation>> ListMineAsync(Guid userId, CancellationToken cancellationToken)
    {
        var pending = await dbContext.Set<GroupMember>()
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == GroupMemberStatus.Invited)
            .ToListAsync(cancellationToken);
        if (pending.Count == 0)
        {
            return [];
        }

        var groupIds = pending.Select(m => m.GroupId).ToList();
        var groups = await dbContext.Set<Group>().AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, cancellationToken);
        var names = await displayNames.GetDisplayNamesAsync(groups.Values.Select(g => g.CreatorId).ToList(), cancellationToken);

        return pending
            .Where(m => groups.ContainsKey(m.GroupId))
            .OrderByDescending(m => m.InvitedAt)
            .ThenBy(m => m.Id)
            .Select(m =>
            {
                var group = groups[m.GroupId];
                var creator = names.GetValueOrDefault(group.CreatorId) is { Length: > 0 } display ? display : Fallback;
                return new PendingInvitation(group.Id, group.Name, creator, m.InvitedAt);
            })
            .ToList();
    }

    /// <summary>Aceitar/recusar: o convidado age (não é membro ainda); sem convite → o mesmo 404.</summary>
    private Task<GroupResult<bool>> RespondAsync(Guid userId, Guid groupId, bool accept, CancellationToken cancellationToken) =>
        GroupLocking.RunAsync<bool>(dbContext, groupId, async (group, rows) =>
        {
            var mine = rows.FirstOrDefault(m => m.UserId == userId && m.Status == GroupMemberStatus.Invited);
            if (mine is null)
            {
                return GroupResult<bool>.Of(GroupOutcome.InvitationNotFound);
            }

            var now = timeProvider.GetUtcNow();
            var changed = accept
                ? await dbContext.Set<GroupMember>()
                    .Where(m => m.Id == mine.Id && m.Status == GroupMemberStatus.Invited)
                    .ExecuteUpdateAsync(
                        set => set.SetProperty(m => m.Status, GroupMemberStatus.Member).SetProperty(m => m.JoinedAt, now),
                        cancellationToken)
                : await dbContext.Set<GroupMember>()
                    .Where(m => m.Id == mine.Id && m.Status == GroupMemberStatus.Invited)
                    .ExecuteDeleteAsync(cancellationToken);
            if (changed != 1)
            {
                return GroupResult<bool>.Of(GroupOutcome.InvitationNotFound);
            }

            // Só quem aceita avisa o criador; recusa e cancelamento não notificam. Mesma transação (atomicidade).
            if (accept)
            {
                notificationPublisher.Publish(new NotificationRequest(
                    NotificationTypes.GroupInviteAccepted,
                    group.CreatorId,
                    userId,
                    null,
                    null,
                    new Dictionary<string, string> { [NotificationDataKeys.GroupId] = groupId.ToString() }));
            }

            return GroupResult<bool>.Success(true);
        }, cancellationToken);

    /// <summary>
    /// E-mail (contém <c>@</c>): conta verificada pelo e-mail exato. Nome: ids com aquele nome exato, sem o
    /// próprio usuário, só os verificados; 0 → não encontrado, 1 → convida, 2 ou mais → ambíguo (pede o e-mail).
    /// </summary>
    private async Task<(Guid? Id, GroupOutcome Failure)> ResolveAsync(Guid callerId, string query, CancellationToken cancellationToken)
    {
        if (query.Contains('@'))
        {
            var byEmail = await emailLookup.FindVerifiedIdAsync(query, cancellationToken);
            if (byEmail is null)
            {
                return (null, GroupOutcome.UserNotFound);
            }

            return byEmail == callerId ? (null, GroupOutcome.CannotInviteSelf) : (byEmail, GroupOutcome.Ok);
        }

        var candidates = await nameLookup.FindIdsAsync(query, NameCandidateLimit, cancellationToken);
        var others = candidates.Where(id => id != callerId).ToList();
        var verified = await verificationLookup.GetVerifiedAsync(others, cancellationToken);
        var matches = others.Where(verified.Contains).ToList();

        return matches.Count switch
        {
            0 => (null, candidates.Contains(callerId) ? GroupOutcome.CannotInviteSelf : GroupOutcome.UserNotFound),
            1 => (matches[0], GroupOutcome.Ok),
            _ => (null, GroupOutcome.UserAmbiguous),
        };
    }

    internal static string? NormalizeQuery(string? query)
    {
        if (query is null || query.Any(char.IsControl))
        {
            return null;
        }

        var clean = string.Join(' ', query.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return clean.Length is >= 1 and <= MaxQueryLength ? clean : null;
    }
}
