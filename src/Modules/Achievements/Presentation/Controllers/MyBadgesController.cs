using System.Security.Claims;
using Fecha11.Modules.Achievements.Application;
using Fecha11.Modules.Achievements.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Achievements.Presentation.Controllers;

/// <summary>
/// <c>GET /api/v1/me/badges</c> (spec 0023, ADR 0027): o catálogo inteiro com o estado do usuário do token. A
/// chamada <b>concede</b> os emblemas merecidos (idempotente; é o gatilho "ao abrir o perfil"). Só o próprio
/// usuário; <c>Cache-Control: no-store</c>.
/// </summary>
[ApiController]
[Route("api/v1/me/badges")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyBadgesController(EvaluateBadgesUseCase useCase) : ControllerBase
{
    [HttpGet]
    [EnableRateLimiting(RateLimiterPolicyNames.Badges)]
    [ProducesResponseType(typeof(BadgesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var badges = await useCase.ExecuteAsync(userId, cancellationToken);

        return Ok(new BadgesResponse(badges
            .Select(view => new BadgeResponse(
                view.Badge.Id,
                view.Badge.Name,
                view.Badge.Description,
                view.Badge.Icon,
                view.Unlocked,
                view.UnlockedAt))
            .ToList()));
    }
}

public sealed record BadgeResponse(string Id, string Name, string Description, string Icon, bool Unlocked, DateTimeOffset? UnlockedAt);

public sealed record BadgesResponse(IReadOnlyList<BadgeResponse> Items);
