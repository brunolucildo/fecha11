using System.Security.Claims;
using Fecha11.Modules.Groups.Application;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Groups.Presentation.Controllers;

public sealed record CreateGroupRequest(string? Name);

public sealed record GroupSummaryResponse(Guid Id, string Name, bool IsCreator, int MemberCount);

public sealed record GroupListResponse(IReadOnlyList<GroupSummaryResponse> Items);

public sealed record GroupMemberResponse(Guid MemberId, string DisplayName, string Role, bool IsMe);

public sealed record GroupInvitationResponse(Guid MemberId, string DisplayName);

public sealed record GroupDetailResponse(
    Guid Id,
    string Name,
    bool IsCreator,
    IReadOnlyList<GroupMemberResponse> Members,
    IReadOnlyList<GroupInvitationResponse> Invitations);

/// <summary>
/// Grupos de amigos (spec 0024, ADR 0028). <c>userId</c> sempre do claim do JWT; a API nunca devolve o
/// <c>userId</c> de outras pessoas (só o <c>memberId</c> opaco). Grupo inexistente, não membro e convidado:
/// o mesmo <c>404</c> (R9).
/// </summary>
[ApiController]
[Route("api/v1/groups")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class GroupsController(GroupUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost]
    [ProducesResponseType(typeof(GroupSummaryResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateGroupRequest? request, CancellationToken cancellationToken)
    {
        var result = await useCases.CreateAsync(CurrentUserId, request?.Name, cancellationToken);
        return result.Outcome == GroupOutcome.Ok
            ? StatusCode(StatusCodes.Status201Created, ToResponse(result.Value!))
            : ProblemFor(result.Outcome);
    }

    [HttpGet]
    [ProducesResponseType(typeof(GroupListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var groups = await useCases.ListAsync(CurrentUserId, cancellationToken);
        return Ok(new GroupListResponse(groups.Select(ToResponse).ToList()));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(GroupDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await useCases.GetAsync(CurrentUserId, id, cancellationToken);
        if (result.Outcome != GroupOutcome.Ok)
        {
            return ProblemFor(result.Outcome);
        }

        var detail = result.Value!;
        return Ok(new GroupDetailResponse(
            detail.Id,
            detail.Name,
            detail.IsCreator,
            detail.Members.Select(m => new GroupMemberResponse(m.MemberId, m.DisplayName, m.Role.ToString(), m.IsMe)).ToList(),
            detail.Invitations.Select(i => new GroupInvitationResponse(i.MemberId, i.DisplayName)).ToList()));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.DeleteAsync(CurrentUserId, id, cancellationToken));

    [HttpPost("{id:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Leave(Guid id, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.LeaveAsync(CurrentUserId, id, cancellationToken));

    [HttpDelete("{id:guid}/members/{memberId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveMember(Guid id, Guid memberId, CancellationToken cancellationToken) =>
        NoContentOrProblem(await useCases.RemoveMemberAsync(CurrentUserId, id, memberId, cancellationToken));

    private static GroupSummaryResponse ToResponse(GroupSummary group) =>
        new(group.Id, group.Name, group.IsCreator, group.MemberCount);

    private IActionResult NoContentOrProblem(GroupResult<bool> result) =>
        result.Outcome == GroupOutcome.Ok ? NoContent() : ProblemFor(result.Outcome);

    private ObjectResult ProblemFor(GroupOutcome outcome) => outcome switch
    {
        GroupOutcome.InvalidName => Problem(
            type: "https://fecha11.app/errors/invalid-group",
            title: "Nome de grupo inválido",
            detail: "O nome do grupo deve ter de 2 a 60 caracteres.",
            statusCode: StatusCodes.Status400BadRequest),
        GroupOutcome.LimitReached => Problem(
            type: "https://fecha11.app/errors/group-limit-reached",
            title: "Limite de grupos atingido",
            detail: $"Você já criou {GroupUseCases.MaxCreatedGroups} grupos. Exclua um para criar outro.",
            statusCode: StatusCodes.Status409Conflict),
        GroupOutcome.NotCreator => Problem(
            type: "https://fecha11.app/errors/not-group-creator",
            title: "Ação só do criador",
            detail: "Só quem criou o grupo pode fazer isso.",
            statusCode: StatusCodes.Status403Forbidden),
        GroupOutcome.CreatorCannotLeave => Problem(
            type: "https://fecha11.app/errors/creator-cannot-leave",
            title: "O criador não pode sair",
            detail: "Remova os outros membros ou exclua o grupo.",
            statusCode: StatusCodes.Status409Conflict),
        GroupOutcome.MemberNotFound => Problem(
            type: "https://fecha11.app/errors/member-not-found",
            title: "Membro não encontrado",
            detail: "Não encontramos esse membro no grupo.",
            statusCode: StatusCodes.Status404NotFound),
        _ => Problem(
            type: "https://fecha11.app/errors/group-not-found",
            title: "Grupo não encontrado",
            detail: "Não encontramos esse grupo.",
            statusCode: StatusCodes.Status404NotFound),
    };
}
