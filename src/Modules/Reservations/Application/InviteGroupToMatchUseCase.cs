using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Groups;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

public enum GroupInviteOutcome
{
    Ok,
    MatchNotFound,
    NotOrganizer,
    GroupNotFound,
    NoOpenOccurrence,
}

public sealed record InvitedMember(Guid MemberId, string Name, string Status);

public sealed record NotInvitedMember(Guid MemberId, string Name, string Reason);

public sealed record GroupInviteResult(
    GroupInviteOutcome Outcome,
    IReadOnlyList<InvitedMember> Invited,
    IReadOnlyList<NotInvitedMember> NotInvited)
{
    public static GroupInviteResult Failure(GroupInviteOutcome outcome) => new(outcome, [], []);
}

/// <summary>
/// Convite de um grupo inteiro para a próxima ocorrência aberta de uma partida (spec 0025, ADR 0029). Só o
/// organizador, que precisa ser membro confirmado do grupo. Ordem das checagens: partida (404), organizador (403),
/// grupo (404), ocorrência aberta (409), para quem não é organizador nunca poder sondar <c>groupId</c>.
///
/// Cada membro passa pelo mesmo núcleo de <see cref="RequestReservationUseCase"/> (trava da ocorrência, idade,
/// capacidade), <b>sequencialmente e numa transação por membro</b>: a falha de um nunca desfaz os demais. Os
/// motivos de idade, data de nascimento ausente e e-mail não verificado viram o genérico <c>not-eligible</c> (o
/// organizador não pode inferir a idade de ninguém). Quem cancelou a própria reserva nessa ocorrência não é
/// reconvidado (<c>declined</c>). Reenviar o convite é seguro (vira <c>already-reserved</c>).
/// </summary>
public sealed class InviteGroupToMatchUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IGroupMembersLookup groupMembersLookup,
    IUserVerificationLookup userVerificationLookup,
    IUserDisplayNameLookup userDisplayNameLookup,
    RequestReservationUseCase requestReservationUseCase)
{
    private const string NameFallback = "Participante";

    public const string ReasonOccurrenceFull = "occurrence-full";
    public const string ReasonNotEligible = "not-eligible";
    public const string ReasonAlreadyReserved = "already-reserved";
    public const string ReasonAlreadyWaitlisted = "already-waitlisted";
    public const string ReasonDeclined = "declined";
    public const string ReasonOccurrenceClosed = "occurrence-closed";

    public async Task<GroupInviteResult> ExecuteAsync(
        Guid callerId,
        Guid matchId,
        Guid groupId,
        CancellationToken cancellationToken)
    {
        var next = await occurrenceInfoProvider.GetNextOpenAsync(matchId, cancellationToken);
        if (next is null)
        {
            return GroupInviteResult.Failure(GroupInviteOutcome.MatchNotFound);
        }

        if (next.OrganizerId != callerId)
        {
            return GroupInviteResult.Failure(GroupInviteOutcome.NotOrganizer);
        }

        var members = await groupMembersLookup.GetInvitableMembersAsync(groupId, callerId, cancellationToken);
        if (members is null)
        {
            return GroupInviteResult.Failure(GroupInviteOutcome.GroupNotFound);
        }

        if (next.Occurrence is not { } occurrence)
        {
            return GroupInviteResult.Failure(GroupInviteOutcome.NoOpenOccurrence);
        }

        var userIds = members.Select(member => member.UserId).ToList();
        var verified = await userVerificationLookup.GetVerifiedAsync(userIds, cancellationToken);
        var names = await userDisplayNameLookup.GetDisplayNamesAsync(userIds, cancellationToken);
        var existing = await LoadExistingStatusesAsync(occurrence.OccurrenceId, userIds, cancellationToken);

        var invited = new List<InvitedMember>();
        var notInvited = new List<NotInvitedMember>();

        foreach (var member in members)
        {
            var name = names.GetValueOrDefault(member.UserId) is { Length: > 0 } display ? display : NameFallback;

            var shortcut = ShortcutReason(member.UserId, verified, existing);
            if (shortcut is not null)
            {
                notInvited.Add(new NotInvitedMember(member.MemberId, name, shortcut));
                continue;
            }

            var result = await requestReservationUseCase.ExecuteForGroupInviteAsync(
                new RequestReservationInput(matchId, occurrence.OccurrenceId, member.UserId),
                callerId,
                cancellationToken);

            if (result.Outcome == RequestReservationOutcome.Created)
            {
                invited.Add(new InvitedMember(member.MemberId, name, result.Reservation!.Status.ToString()));
            }
            else
            {
                notInvited.Add(new NotInvitedMember(member.MemberId, name, ToReason(result.Outcome)));
            }
        }

        return new GroupInviteResult(GroupInviteOutcome.Ok, invited, notInvited);
    }

    private static string? ShortcutReason(
        Guid userId,
        IReadOnlySet<Guid> verified,
        IReadOnlyDictionary<Guid, MatchReservationStatus> existing)
    {
        if (!verified.Contains(userId))
        {
            return ReasonNotEligible;
        }

        return existing.TryGetValue(userId, out var status)
            ? status switch
            {
                MatchReservationStatus.Waitlisted => ReasonAlreadyWaitlisted,
                MatchReservationStatus.Cancelled => ReasonDeclined,
                _ => ReasonAlreadyReserved,
            }
            : null;
    }

    /// <summary>Situação mais relevante de cada usuário na ocorrência: ativa, depois espera, depois cancelada pelo próprio.</summary>
    private async Task<IReadOnlyDictionary<Guid, MatchReservationStatus>> LoadExistingStatusesAsync(
        Guid occurrenceId,
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.OccurrenceId == occurrenceId
                && userIds.Contains(reservation.UserId)
                && (reservation.Status == MatchReservationStatus.Pending
                    || reservation.Status == MatchReservationStatus.Confirmed
                    || reservation.Status == MatchReservationStatus.Waitlisted
                    || reservation.Status == MatchReservationStatus.Cancelled))
            .Select(reservation => new { reservation.UserId, reservation.Status })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(row => row.UserId)
            .ToDictionary(group => group.Key, group => group.Select(row => row.Status).MinBy(Priority));
    }

    private static int Priority(MatchReservationStatus status) => status switch
    {
        MatchReservationStatus.Pending or MatchReservationStatus.Confirmed => 0,
        MatchReservationStatus.Waitlisted => 1,
        _ => 2,
    };

    private static string ToReason(RequestReservationOutcome outcome) => outcome switch
    {
        RequestReservationOutcome.OccurrenceFull => ReasonOccurrenceFull,
        RequestReservationOutcome.AgeNotAllowed or RequestReservationOutcome.BirthDateRequired => ReasonNotEligible,
        RequestReservationOutcome.AlreadyReserved => ReasonAlreadyReserved,
        RequestReservationOutcome.AlreadyWaitlisted => ReasonAlreadyWaitlisted,
        _ => ReasonOccurrenceClosed,
    };
}
