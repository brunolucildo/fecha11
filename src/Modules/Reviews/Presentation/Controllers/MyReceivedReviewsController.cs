using System.Security.Claims;
using Fecha11.Modules.Reviews.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Reviews.Presentation.Controllers;

/// <summary>
/// <c>GET /api/v1/me/reviews/received</c> (spec 0021): avaliações recebidas pelo usuário como organizador.
/// O comentário é privado: só o organizador avaliado (sem o autor) e o próprio autor o leem.
/// </summary>
[ApiController]
[Route("api/v1/me/reviews")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyReceivedReviewsController(ReceivedReviewsUseCase useCase) : ControllerBase
{
    [HttpGet("received")]
    [ProducesResponseType(typeof(ReceivedReviewsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetReceived([FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await useCase.ExecuteAsync(userId, page, pageSize, cancellationToken);
        return Ok(new ReceivedReviewsResponse(
            result.Items.Select(i => new ReceivedReviewResponse(i.Rating, i.Comment, i.CreatedAt, i.MatchName, i.OccurrenceStartsAt)).ToList(),
            result.Page,
            result.PageSize,
            result.TotalCount,
            result.Average,
            result.HasNextPage));
    }
}

public sealed record ReceivedReviewResponse(int Rating, string? Comment, DateTimeOffset CreatedAt, string MatchName, DateTimeOffset? OccurrenceStartsAt);

public sealed record ReceivedReviewsResponse(
    IReadOnlyList<ReceivedReviewResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    decimal? Average,
    bool HasNextPage);
