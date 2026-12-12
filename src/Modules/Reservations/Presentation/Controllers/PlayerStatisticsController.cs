using Fecha11.Modules.Reservations.Application;
using Fecha11.Modules.Reservations.Infrastructure;
using Fecha11.Shared.Authorization;
using Fecha11.Shared.Contracts.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Reservations.Presentation.Controllers;

/// <summary>
/// <c>GET /api/v1/users/{id}/statistics</c> (spec 0022, ADR 0026): só contagens agregadas, para qualquer usuário
/// autenticado e verificado, sem ids de partida/ocorrência/participantes nem nomes. Resposta <c>no-store</c>.
/// </summary>
[ApiController]
[Route("api/v1/users/{id:guid}/statistics")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class PlayerStatisticsController(
    PlayerStatisticsUseCase useCase,
    IUserExistenceLookup userExistenceLookup) : ControllerBase
{
    [HttpGet]
    [EnableRateLimiting(RateLimiterPolicyNames.PlayerStatistics)]
    [ProducesResponseType(typeof(PlayerStatisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";

        if (!await userExistenceLookup.ExistsAsync(id, cancellationToken))
        {
            return Problem(
                type: "https://fecha11.app/errors/not-found",
                title: "Usuário não encontrado",
                detail: "O usuário informado não existe.",
                statusCode: StatusCodes.Status404NotFound);
        }

        var stats = await useCase.ExecuteAsync(id, cancellationToken);
        return Ok(new PlayerStatisticsResponse(
            stats.TotalPlayed,
            stats.ByCategory.Select(c => new StatisticsCountResponse(c.Id, c.Count)).ToList(),
            stats.ByLevel.Select(c => new StatisticsCountResponse(c.Id, c.Count)).ToList(),
            stats.Organized,
            stats.LongestStreak));
    }
}

/// <summary>Contagem por categoria/nível.</summary>
public sealed record StatisticsCountResponse(string Id, int Count);

/// <summary>Corpo de <c>GET /api/v1/users/{id}/statistics</c>: <c>totalPlayed</c>, <c>byCategory</c> e <c>byLevel</c> contam jogos (ocorrências); <c>organized</c> conta partidas.</summary>
public sealed record PlayerStatisticsResponse(
    int TotalPlayed,
    IReadOnlyList<StatisticsCountResponse> ByCategory,
    IReadOnlyList<StatisticsCountResponse> ByLevel,
    int Organized,
    int LongestStreak);
