using System.Security.Claims;
using Fecha11.Modules.Matches.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Matches.Presentation.Controllers;

/// <summary>
/// "Minhas Organizadas" (spec 0012, R5–R8). <c>organizerId</c> sempre do claim
/// do JWT; nunca é aceito por parâmetro. Controller fino: valida
/// <c>section</c>, normaliza <c>page</c>/<c>pageSize</c> como as demais listas e
/// delega a <see cref="ListMyMatchesUseCase"/>.
/// </summary>
[ApiController]
[Route("api/v1/me/matches")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyMatchesController(ListMyMatchesUseCase listMyMatchesUseCase) : ControllerBase
{
    /// <summary>
    /// Lista as ocorrências das partidas do usuário por seção (<c>Active</c>,
    /// padrão, ou <c>Past</c>). <c>section</c> inválida é <c>400</c>;
    /// <c>page</c>/<c>pageSize</c> inválidos são normalizados (padrão 20, máx 50).
    /// <c>pendingCount</c> só é calculado em <c>Active</c>.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(MyMatchesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] string? section = null,
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        MyMatchSection parsedSection;
        if (string.IsNullOrEmpty(section))
        {
            parsedSection = MyMatchSection.Active;
        }
        else if (!Enum.TryParse(section, ignoreCase: false, out parsedSection)
            || !Enum.IsDefined(parsedSection)
            || parsedSection.ToString() != section)
        {
            ModelState.AddModelError(nameof(section), "A seção deve ser Active ou Past.");
            return ValidationProblem(ModelState);
        }

        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var result = await listMyMatchesUseCase.ExecuteAsync(
            new ListMyMatchesInput(organizerId, parsedSection, parsedPage, parsedPageSize),
            cancellationToken);

        return Ok(new MyMatchesResponse(
            result.Items
                .Select(item => new MyMatchItemResponse(
                    item.MatchId,
                    item.OccurrenceId,
                    item.Name,
                    item.SportCategoryId,
                    item.StartsAt,
                    item.City,
                    item.State,
                    item.MatchStatus,
                    item.OccurrenceStatus,
                    item.TotalCapacity,
                    item.ConfirmedCount,
                    item.AvailableSlots,
                    item.PendingCount,
                    item.ShareCode,
                    item.Neighborhood,
                    item.IsSeries))
                .ToList(),
            result.Page,
            result.PageSize,
            result.HasNextPage));
    }
}

/// <summary>
/// Item de <c>GET /me/matches</c>; nunca contém <c>organizerId</c>, endereço
/// além de cidade/UF nem coordenadas.
/// </summary>
public sealed record MyMatchItemResponse(
    Guid MatchId,
    Guid OccurrenceId,
    string Name,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string City,
    string State,
    string MatchStatus,
    string OccurrenceStatus,
    int TotalCapacity,
    int ConfirmedCount,
    int AvailableSlots,
    int PendingCount,
    string ShareCode,
    string? Neighborhood,
    bool IsSeries);

/// <summary>Corpo do <c>200</c> de <c>GET /me/matches</c> (sem <c>totalCount</c>).</summary>
public sealed record MyMatchesResponse(
    IReadOnlyList<MyMatchItemResponse> Items,
    int Page,
    int PageSize,
    bool HasNextPage);
