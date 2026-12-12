using System.Security.Claims;
using Fecha11.Modules.Reviews.Application;
using Fecha11.Modules.Reviews.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Reviews.Presentation.Controllers;

public sealed record SubmitReviewRequest(int Rating, string? Comment);

public sealed record ReviewResponse(short Rating, string? Comment, DateTimeOffset CreatedAt, DateTimeOffset CanEditUntil);

public sealed record MyReviewResponse(short Rating, string? Comment, DateTimeOffset CreatedAt, DateTimeOffset CanEditUntil, bool CanEdit);

public sealed record MyReviewStateResponse(bool CanReview, string? Reason, MyReviewResponse? Review);

/// <summary>
/// Avaliar uma ocorrência e ver a própria avaliação (spec 0021, R1–R3/R5–R8). <c>userId</c> sempre do
/// claim do JWT. O comentário nunca é devolvido em erro nem logado. Ocorrência inexistente ou de
/// outra partida: o mesmo 404.
/// </summary>
[ApiController]
[Route("api/v1/matches/{id:guid}/occurrences/{occurrenceId:guid}/reviews")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class ReviewsController(ReviewUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.ReviewMutations)]
    [ProducesResponseType(typeof(ReviewResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ReviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Submit(
        Guid id,
        Guid occurrenceId,
        [FromBody] SubmitReviewRequest? request,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return InvalidReviewProblem();
        }

        var result = await useCases.SubmitAsync(CurrentUserId, id, occurrenceId, request.Rating, request.Comment, cancellationToken);

        return result.Outcome switch
        {
            SubmitReviewOutcome.Created => StatusCode(StatusCodes.Status201Created, ToResponse(result.Review!)),
            SubmitReviewOutcome.Updated => Ok(ToResponse(result.Review!)),
            SubmitReviewOutcome.Invalid => InvalidReviewProblem(),
            SubmitReviewOutcome.Refused => RefusalProblem(result.Refusal!),
            _ => NotFoundProblem(),
        };
    }

    [HttpGet("mine")]
    [ProducesResponseType(typeof(MyReviewStateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMine(Guid id, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var state = await useCases.GetMineAsync(CurrentUserId, id, occurrenceId, cancellationToken);
        if (state is null)
        {
            return NotFoundProblem();
        }

        var review = state.Review is { } mine
            ? new MyReviewResponse(mine.Rating, mine.Comment, mine.CreatedAt, mine.CanEditUntil, mine.CanEdit)
            : null;

        return Ok(new MyReviewStateResponse(state.CanReview, state.Reason, review));
    }

    private static ReviewResponse ToResponse(MyReview review) =>
        new(review.Rating, review.Comment, review.CreatedAt, review.CanEditUntil);

    private ObjectResult InvalidReviewProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-review",
        title: "Avaliação inválida",
        detail: "A nota deve ser um número inteiro de 1 a 5 e o comentário, se houver, ter até 500 caracteres.",
        statusCode: StatusCodes.Status400BadRequest);

    private ObjectResult NotFoundProblem() => Problem(
        type: "https://fecha11.app/errors/not-found",
        title: "Partida não encontrada",
        detail: "Não encontramos essa partida.",
        statusCode: StatusCodes.Status404NotFound);

    private ObjectResult RefusalProblem(string refusal) => refusal switch
    {
        ReviewRefusals.OwnMatch => Problem(
            type: $"https://fecha11.app/errors/{refusal}",
            title: "Avaliação não permitida",
            detail: "Você é o organizador desta partida e não pode avaliá-la.",
            statusCode: StatusCodes.Status403Forbidden),
        ReviewRefusals.NotParticipant => Problem(
            type: $"https://fecha11.app/errors/{refusal}",
            title: "Avaliação não permitida",
            detail: "Só quem jogou esta partida pode avaliá-la.",
            statusCode: StatusCodes.Status403Forbidden),
        ReviewRefusals.OccurrenceCancelled => Problem(
            type: $"https://fecha11.app/errors/{refusal}",
            title: "Partida cancelada",
            detail: "Esta partida foi cancelada e não aceita avaliações.",
            statusCode: StatusCodes.Status409Conflict),
        ReviewRefusals.OccurrenceNotEnded => Problem(
            type: $"https://fecha11.app/errors/{refusal}",
            title: "A partida ainda não terminou",
            detail: "Você poderá avaliar depois que a partida terminar.",
            statusCode: StatusCodes.Status409Conflict),
        _ => Problem(
            type: $"https://fecha11.app/errors/{ReviewRefusals.EditWindowClosed}",
            title: "Prazo de edição encerrado",
            detail: "Sua avaliação só pode ser editada por 7 dias depois do envio.",
            statusCode: StatusCodes.Status409Conflict),
    };
}
