using System.Security.Claims;
using Fecha11.Modules.Reservations.Application;
using Fecha11.Modules.Reservations.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Reservations.Presentation.Controllers;

public sealed record GroupInviteRequest(Guid? GroupId);

public sealed record InvitedMemberResponse(Guid MemberId, string Name, string Status);

public sealed record NotInvitedMemberResponse(Guid MemberId, string Name, string Reason);

public sealed record GroupInviteResponse(
    IReadOnlyList<InvitedMemberResponse> Invited,
    IReadOnlyList<NotInvitedMemberResponse> NotInvited);

/// <summary>
/// Convite de grupo a uma partida (spec 0025, ADR 0029): o organizador (membro do grupo) cria a reserva dos membros
/// confirmados na próxima ocorrência aberta. A resposta usa só <c>memberId</c> opaco e nome, nunca <c>userId</c>,
/// e-mail, idade ou data de nascimento. Resultado parcial é esperado (<c>200</c>).
/// </summary>
[ApiController]
[Route("api/v1/matches/{id:guid}/group-invites")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class GroupInvitesController(InviteGroupToMatchUseCase useCase) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.GroupMatchInvites)]
    [ProducesResponseType(typeof(GroupInviteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Invite(Guid id, [FromBody] GroupInviteRequest? request, CancellationToken cancellationToken)
    {
        if (request?.GroupId is not { } groupId || groupId == Guid.Empty)
        {
            return Problem(
                type: "https://fecha11.app/errors/invalid-group-invite",
                title: "Grupo não informado",
                detail: "Informe o grupo que será convidado.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var result = await useCase.ExecuteAsync(CurrentUserId, id, groupId, cancellationToken);

        return result.Outcome switch
        {
            GroupInviteOutcome.Ok => Ok(new GroupInviteResponse(
                result.Invited.Select(member => new InvitedMemberResponse(member.MemberId, member.Name, member.Status)).ToList(),
                result.NotInvited.Select(member => new NotInvitedMemberResponse(member.MemberId, member.Name, member.Reason)).ToList())),
            GroupInviteOutcome.MatchNotFound => Problem(
                type: "https://fecha11.app/errors/match-not-found",
                title: "Partida não encontrada",
                detail: "Não encontramos essa partida.",
                statusCode: StatusCodes.Status404NotFound),
            GroupInviteOutcome.NotOrganizer => Problem(
                type: "https://fecha11.app/errors/not-organizer",
                title: "Ação só do organizador",
                detail: "Só o organizador da partida pode convidar um grupo.",
                statusCode: StatusCodes.Status403Forbidden),
            GroupInviteOutcome.GroupNotFound => Problem(
                type: "https://fecha11.app/errors/group-not-found",
                title: "Grupo não encontrado",
                detail: "Não encontramos esse grupo.",
                statusCode: StatusCodes.Status404NotFound),
            _ => Problem(
                type: "https://fecha11.app/errors/no-open-occurrence",
                title: "Sem data aberta",
                detail: "Essa partida não tem nenhuma data futura aberta.",
                statusCode: StatusCodes.Status409Conflict),
        };
    }
}
