using System.Security.Claims;
using Fecha11.Modules.Reservations.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Reservations.Presentation.Controllers;

/// <summary>
/// "Minhas Participações" (spec 0012, R1–R4/R8). <c>userId</c> sempre do claim
/// do JWT; nunca é aceito por parâmetro. Controller fino: valida
/// <c>section</c>, normaliza <c>page</c>/<c>pageSize</c> como as demais listas e
/// delega a <see cref="ListMyReservationsUseCase"/>.
/// </summary>
[ApiController]
[Route("api/v1/me/reservations")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyReservationsController(ListMyReservationsUseCase listMyReservationsUseCase) : ControllerBase
{
    /// <summary>
    /// Lista as reservas do usuário por seção (<c>Confirmed</c>, padrão,
    /// <c>Pending</c>, <c>History</c> ou <c>Cancelled</c>). <c>section</c>
    /// inválida é <c>400</c>; <c>page</c>/<c>pageSize</c> inválidos são
    /// normalizados (padrão 20, máx 50).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(MyReservationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] string? section = null,
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        MyReservationSection parsedSection;
        if (string.IsNullOrEmpty(section))
        {
            parsedSection = MyReservationSection.Confirmed;
        }
        else if (!Enum.TryParse(section, ignoreCase: false, out parsedSection)
            || !Enum.IsDefined(parsedSection)
            || parsedSection.ToString() != section)
        {
            ModelState.AddModelError(nameof(section), "A seção deve ser Confirmed, Pending, History ou Cancelled.");
            return ValidationProblem(ModelState);
        }

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var result = await listMyReservationsUseCase.ExecuteAsync(
            new ListMyReservationsInput(userId, parsedSection, parsedPage, parsedPageSize),
            cancellationToken);

        return Ok(new MyReservationsResponse(
            result.Items
                .Select(item => new MyReservationItemResponse(
                    item.ReservationId,
                    item.Status.ToString(),
                    item.Reason?.ToString(),
                    item.MatchId,
                    item.OccurrenceId,
                    item.MatchName,
                    item.SportCategoryId,
                    item.StartsAt,
                    item.City,
                    item.State,
                    item.MatchStatus,
                    item.OccurrenceStatus,
                    item.IsOrganizer,
                    item.AvailableSlots,
                    item.TotalCapacity,
                    item.ConfirmedCount))
                .ToList(),
            result.Page,
            result.PageSize,
            result.HasNextPage));
    }
}

/// <summary>
/// Item de <c>GET /me/reservations</c>; nunca contém <c>organizerId</c>,
/// <c>userId</c>, endereço, coordenadas nem nomes de terceiros.
/// </summary>
public sealed record MyReservationItemResponse(
    Guid ReservationId,
    string Status,
    string? Reason,
    Guid MatchId,
    Guid OccurrenceId,
    string MatchName,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string City,
    string State,
    string MatchStatus,
    string OccurrenceStatus,
    bool IsOrganizer,
    int AvailableSlots,
    int TotalCapacity,
    int ConfirmedCount);

/// <summary>Corpo do <c>200</c> de <c>GET /me/reservations</c> (sem <c>totalCount</c>).</summary>
public sealed record MyReservationsResponse(
    IReadOnlyList<MyReservationItemResponse> Items,
    int Page,
    int PageSize,
    bool HasNextPage);
