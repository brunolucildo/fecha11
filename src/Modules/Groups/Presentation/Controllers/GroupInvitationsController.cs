using System.Security.Claims;
using Fecha11.Modules.Groups.Application;
using Fecha11.Modules.Groups.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Groups.Presentation.Controllers;

public sealed record InviteRequest(string? Query);

public sealed record InvitationCreatedResponse(Guid MemberId, string DisplayName);

public sealed record PendingInvitationResponse(Guid GroupId, string GroupName, string CreatorDisplayName, DateTimeOffset InvitedAt);

public sealed record PendingInvitationsResponse(IReadOnlyList<PendingInvitationResponse> Items);

/// <summary>
/// Convites de grupo (spec 0024, ADR 0028). Só o criador convida (por e-mail ou nome completo exatos) e
/// cancela; o convidado aceita ou recusa. A busca nunca devolve e-mail nem <c>userId</c> e o <c>query</c>
/// nunca é ecoado nem logado.
/// </summary>
[ApiController]
[Route("api/v1/groups")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class GroupInvitationsController(GroupInvitationUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("invitations")]
    [ProducesResponseType(typeof(PendingInvitationsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMine(CancellationToken cancellationToken)
    {
        var items = await useCases.ListMineAsync(CurrentUserId, cancellationToken);
        return Ok(new PendingInvitationsResponse(
            items.Select(i => new PendingInvitationResponse(i.GroupId, i.GroupName, i.CreatorDisplayName, i.InvitedAt)).ToList()));
    }

    [HttpPost("{id:guid}/invitations")]
    [EnableRateLimiting(RateLimiterPolicyNames.GroupInvites)]
    [ProducesResponseType(typeof(InvitationCreatedResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Invite(Guid id, [FromBody] InviteRequest? request, CancellationToken cancellationToken)
    {
        var result = await useCases.InviteAsync(CurrentUserId, id, request?.Query, cancellationToken);
        return result.Outcome == GroupOutcome.Ok
            ? StatusCode(StatusCodes.Status201Created, new InvitationCreatedResponse(result.Value!.MemberId, result.Value.DisplayName))
            : ProblemFor(result.Outcome);
    }

    [HttpDelete("{id:guid}/invitations/{memberId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Cancel(Guid id, Guid memberId, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.CancelAsync(CurrentUserId, id, memberId, cancellationToken));

    [HttpPost("{id:guid}/invitations/accept")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Accept(Guid id, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.AcceptAsync(CurrentUserId, id, cancellationToken));

    [HttpPost("{id:guid}/invitations/decline")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.DeclineAsync(CurrentUserId, id, cancellationToken));

    private IActionResult NoContentOrProblem(GroupResult<bool> result) =>
        result.Outcome == GroupOutcome.Ok ? NoContent() : ProblemFor(result.Outcome);

    private ObjectResult ProblemFor(GroupOutcome outcome) => outcome switch
    {
        GroupOutcome.InvalidQuery => Problem(
            type: "https://fecha11.app/errors/invalid-invite-query",
            title: "Busca inválida",
            detail: "Informe o e-mail completo ou o nome completo da pessoa.",
            statusCode: StatusCodes.Status400BadRequest),
        GroupOutcome.CannotInviteSelf => Problem(
            type: "https://fecha11.app/errors/cannot-invite-self",
            title: "Convite inválido",
            detail: "Você já faz parte do grupo.",
            statusCode: StatusCodes.Status400BadRequest),
        GroupOutcome.NotCreator => Problem(
            type: "https://fecha11.app/errors/not-group-creator",
            title: "Ação só do criador",
            detail: "Só quem criou o grupo pode fazer isso.",
            statusCode: StatusCodes.Status403Forbidden),
        GroupOutcome.UserNotFound => Problem(
            type: "https://fecha11.app/errors/user-not-found",
            title: "Pessoa não encontrada",
            detail: "Não encontramos uma conta verificada com esse e-mail ou nome.",
            statusCode: StatusCodes.Status404NotFound),
        GroupOutcome.InvitationNotFound => Problem(
            type: "https://fecha11.app/errors/invitation-not-found",
            title: "Convite não encontrado",
            detail: "Não encontramos esse convite.",
            statusCode: StatusCodes.Status404NotFound),
        GroupOutcome.UserAmbiguous => Problem(
            type: "https://fecha11.app/errors/user-ambiguous",
            title: "Mais de uma pessoa com esse nome",
            detail: "Há mais de uma pessoa com esse nome. Use o e-mail completo.",
            statusCode: StatusCodes.Status409Conflict),
        GroupOutcome.AlreadyMember => Problem(
            type: "https://fecha11.app/errors/already-member",
            title: "Já é membro",
            detail: "Essa pessoa já faz parte do grupo.",
            statusCode: StatusCodes.Status409Conflict),
        GroupOutcome.AlreadyInvited => Problem(
            type: "https://fecha11.app/errors/already-invited",
            title: "Convite já enviado",
            detail: "Essa pessoa já tem um convite pendente.",
            statusCode: StatusCodes.Status409Conflict),
        GroupOutcome.GroupFull => Problem(
            type: "https://fecha11.app/errors/group-full",
            title: "Grupo cheio",
            detail: $"O grupo atingiu o limite de {GroupUseCases.MaxMembers} pessoas (membros e convites).",
            statusCode: StatusCodes.Status409Conflict),
        _ => Problem(
            type: "https://fecha11.app/errors/group-not-found",
            title: "Grupo não encontrado",
            detail: "Não encontramos esse grupo.",
            statusCode: StatusCodes.Status404NotFound),
    };
}
