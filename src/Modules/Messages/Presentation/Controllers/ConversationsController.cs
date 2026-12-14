using System.Security.Claims;
using Fecha11.Modules.Messages.Application;
using Fecha11.Modules.Messages.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Messages.Presentation.Controllers;

public sealed record StartConversationRequest(string? Kind, Guid? MatchId, Guid? GroupId, Guid? MemberId, Guid? ReservationId);

public sealed record ConversationRefResponse(Guid Id, string CounterpartName, string? CounterpartPhotoUrl);

public sealed record ConversationItemResponse(Guid Id, string CounterpartName, string? CounterpartPhotoUrl, DateTimeOffset? LastMessageAt, string? Preview, bool Unread, bool BlockedByMe);

public sealed record ConversationListResponse(IReadOnlyList<ConversationItemResponse> Items);

public sealed record DmMessageResponse(long Id, bool IsMine, string? Text, DateTimeOffset CreatedAt);

public sealed record DmPageResponse(string CounterpartName, string? CounterpartPhotoUrl, bool BlockedByMe, bool CanWrite, IReadOnlyList<DmMessageResponse> Items, bool HasMore);

public sealed record SendDmRequest(string? Text);

public sealed record ReportRequest(string? Reason);

public sealed record ReportResponse(bool Received);

/// <summary>
/// Mensagem direta 1:1 (spec 0027, ADR 0031). Nunca devolve <c>userId</c>; o destinatário é identificado por
/// contexto compartilhado e a conversa por id opaco.
/// </summary>
[ApiController]
[Route("api/v1/conversations")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class ConversationsController(DirectMessageUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.DmActions)]
    [ProducesResponseType(typeof(ConversationRefResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Start([FromBody] StartConversationRequest? request, CancellationToken cancellationToken)
    {
        var target = new DmTarget(request?.Kind, request?.MatchId, request?.GroupId, request?.MemberId, request?.ReservationId);
        var result = await useCases.StartAsync(CurrentUserId, target, cancellationToken);
        return result.Outcome == DmOutcome.Ok
            ? Ok(new ConversationRefResponse(result.Value!.Id, result.Value.CounterpartName, result.Value.CounterpartPhotoUrl))
            : ProblemFor(result.Outcome);
    }

    [HttpGet]
    [EnableRateLimiting(RateLimiterPolicyNames.DmReads)]
    [ProducesResponseType(typeof(ConversationListResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var items = await useCases.ListAsync(CurrentUserId, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Ok(new ConversationListResponse(
            items.Select(i => new ConversationItemResponse(i.Id, i.CounterpartName, i.CounterpartPhotoUrl, i.LastMessageAt, i.Preview, i.Unread, i.BlockedByMe)).ToList()));
    }

    [HttpGet("{id:guid}/messages")]
    [EnableRateLimiting(RateLimiterPolicyNames.DmReads)]
    [ProducesResponseType(typeof(DmPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Read(
        Guid id,
        [FromQuery] long? after,
        [FromQuery] long? before,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var result = await useCases.ReadAsync(CurrentUserId, id, after, before, limit, cancellationToken);
        if (result.Outcome != DmOutcome.Ok)
        {
            return ProblemFor(result.Outcome);
        }

        Response.Headers.CacheControl = "no-store";
        var page = result.Value!;
        return Ok(new DmPageResponse(
            page.CounterpartName,
            page.CounterpartPhotoUrl,
            page.BlockedByMe,
            page.CanWrite,
            page.Items.Select(m => new DmMessageResponse(m.Id, m.IsMine, m.Text, m.CreatedAt)).ToList(),
            page.HasMore));
    }

    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting(RateLimiterPolicyNames.DmMessages)]
    [ProducesResponseType(typeof(DmMessageResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Send(Guid id, [FromBody] SendDmRequest? request, CancellationToken cancellationToken)
    {
        var result = await useCases.SendAsync(CurrentUserId, id, request?.Text, cancellationToken);
        return result.Outcome == DmOutcome.Ok
            ? StatusCode(StatusCodes.Status201Created, new DmMessageResponse(result.Value!.Id, result.Value.IsMine, result.Value.Text, result.Value.CreatedAt))
            : ProblemFor(result.Outcome);
    }

    [HttpPut("{id:guid}/block")]
    [EnableRateLimiting(RateLimiterPolicyNames.DmActions)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Block(Guid id, CancellationToken cancellationToken) => SetBlock(id, true, cancellationToken);

    [HttpDelete("{id:guid}/block")]
    [EnableRateLimiting(RateLimiterPolicyNames.DmActions)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Unblock(Guid id, CancellationToken cancellationToken) => SetBlock(id, false, cancellationToken);

    [HttpPost("{id:guid}/report")]
    [EnableRateLimiting(RateLimiterPolicyNames.DmActions)]
    [ProducesResponseType(typeof(ReportResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Report(Guid id, [FromBody] ReportRequest? request, CancellationToken cancellationToken)
    {
        var result = await useCases.ReportAsync(CurrentUserId, id, request?.Reason, cancellationToken);
        if (result.Outcome != DmOutcome.Ok)
        {
            return ProblemFor(result.Outcome);
        }

        var body = new ReportResponse(true);
        return result.Value!.Created ? StatusCode(StatusCodes.Status201Created, body) : Ok(body);
    }

    private async Task<IActionResult> SetBlock(Guid id, bool block, CancellationToken cancellationToken)
    {
        var outcome = await useCases.SetBlockAsync(CurrentUserId, id, block, cancellationToken);
        return outcome == DmOutcome.Ok ? NoContent() : ProblemFor(outcome);
    }

    private ObjectResult ProblemFor(DmOutcome outcome) => outcome switch
    {
        DmOutcome.InvalidTarget => Problem(StatusCodes.Status400BadRequest, "invalid-target", "Destinatário inválido", "Informe o contexto da conversa."),
        DmOutcome.CannotMessageSelf => Problem(StatusCodes.Status400BadRequest, "cannot-message-self", "Conversa inválida", "Você não pode enviar mensagem para si mesmo."),
        DmOutcome.TargetNotFound => Problem(StatusCodes.Status404NotFound, "target-not-found", "Não foi possível iniciar a conversa", "Não foi possível iniciar a conversa."),
        DmOutcome.ConversationNotFound => Problem(StatusCodes.Status404NotFound, "conversation-not-found", "Conversa não encontrada", "Esta conversa não existe ou você não tem acesso a ela."),
        DmOutcome.BlockedByMe => Problem(StatusCodes.Status409Conflict, "blocked-by-me", "Você bloqueou esta pessoa", "Desbloqueie para enviar mensagens."),
        DmOutcome.MessageNotSent => Problem(StatusCodes.Status409Conflict, "message-not-sent", "Mensagem não enviada", "Não foi possível enviar a mensagem."),
        DmOutcome.InvalidReport => Problem(StatusCodes.Status400BadRequest, "invalid-report", "Denúncia inválida", "O motivo deve ter até 500 caracteres."),
        DmOutcome.InvalidMessage => Problem(StatusCodes.Status400BadRequest, "invalid-message", "Mensagem inválida", "A mensagem deve ter de 1 a 2000 caracteres."),
        _ => Problem(StatusCodes.Status400BadRequest, "invalid-cursor", "Cursor inválido", "Use apenas um entre 'after' e 'before'."),
    };

    private ObjectResult Problem(int status, string code, string title, string detail) =>
        new(new ProblemDetails
        {
            Type = $"https://fecha11.app/errors/{code}",
            Title = title,
            Status = status,
            Detail = detail,
        })
        { StatusCode = status };
}
