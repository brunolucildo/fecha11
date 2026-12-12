using System.Security.Claims;
using Fecha11.Modules.Chat.Application;
using Fecha11.Modules.Chat.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Chat.Presentation.Controllers;

public sealed record ChatMessageResponse(long Id, string AuthorName, bool IsMine, string? Text, DateTimeOffset CreatedAt);

public sealed record ChatPageResponse(IReadOnlyList<ChatMessageResponse> Items, bool CanWrite, bool HasMore);

public sealed record SendChatMessageRequest(string? Text);

/// <summary>
/// Chat da ocorrência (spec 0026, ADR 0030). Só organizador e participante confirmado leem e escrevem; qualquer
/// outro caso é <c>404 chat-not-found</c>. Nunca devolve o <c>userId</c> dos autores.
/// </summary>
[ApiController]
[Route("api/v1/matches/{id:guid}/occurrences/{occurrenceId:guid}/chat")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class ChatController(ChatUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    [EnableRateLimiting(RateLimiterPolicyNames.ChatReads)]
    [ProducesResponseType(typeof(ChatPageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> List(
        Guid id,
        Guid occurrenceId,
        [FromQuery] long? after,
        [FromQuery] long? before,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var result = await useCases.ListAsync(CurrentUserId, id, occurrenceId, after, before, limit, cancellationToken);
        if (result.Outcome != ChatOutcome.Ok)
        {
            return ProblemFor(result.Outcome);
        }

        Response.Headers.CacheControl = "no-store";
        var page = result.Value!;
        return Ok(new ChatPageResponse(page.Items.Select(ToResponse).ToList(), page.CanWrite, page.HasMore));
    }

    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.ChatMessages)]
    [ProducesResponseType(typeof(ChatMessageResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Send(
        Guid id,
        Guid occurrenceId,
        [FromBody] SendChatMessageRequest? request,
        CancellationToken cancellationToken)
    {
        var result = await useCases.SendAsync(CurrentUserId, id, occurrenceId, request?.Text, cancellationToken);
        return result.Outcome == ChatOutcome.Ok
            ? StatusCode(StatusCodes.Status201Created, ToResponse(result.Value!))
            : ProblemFor(result.Outcome);
    }

    private static ChatMessageResponse ToResponse(ChatMessageView v) => new(v.Id, v.AuthorName, v.IsMine, v.Text, v.CreatedAt);

    private ObjectResult ProblemFor(ChatOutcome outcome) => outcome switch
    {
        ChatOutcome.NotFound => Problem(StatusCodes.Status404NotFound, "chat-not-found", "Chat não encontrado", "Este chat não existe ou você não tem acesso a ele."),
        ChatOutcome.Closed => Problem(StatusCodes.Status409Conflict, "chat-closed", "Chat encerrado", "O chat desta partida está encerrado e aceita apenas leitura."),
        ChatOutcome.InvalidMessage => Problem(StatusCodes.Status400BadRequest, "invalid-message", "Mensagem inválida", "A mensagem deve ter de 1 a 2000 caracteres."),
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
