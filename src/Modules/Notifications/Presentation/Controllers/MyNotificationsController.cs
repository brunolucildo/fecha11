using System.Security.Claims;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Notifications.Presentation.Controllers;

/// <summary>
/// Notificações in-app do usuário (spec 0018, R9–R11). <c>userId</c> sempre do
/// claim do JWT; nunca é aceito por parâmetro. Notificação de outro usuário é
/// indistinguível de inexistente (<c>404</c>).
/// </summary>
[ApiController]
[Route("api/v1/me/notifications")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyNotificationsController(
    ListNotificationsUseCase listNotificationsUseCase,
    GetUnreadCountUseCase getUnreadCountUseCase,
    MarkNotificationReadUseCase markNotificationReadUseCase,
    MarkAllNotificationsReadUseCase markAllNotificationsReadUseCase) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>Feed paginado; <c>page</c>/<c>pageSize</c> inválidos são normalizados (padrão 20, máx 50).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(NotificationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var result = await listNotificationsUseCase.ExecuteAsync(
            new ListNotificationsInput(CurrentUserId, parsedPage, parsedPageSize),
            cancellationToken);

        return Ok(new NotificationsResponse(
            result.Items
                .Select(item => new NotificationItemResponse(
                    item.Id,
                    item.Type,
                    item.Text,
                    item.Link,
                    item.CreatedAt,
                    item.IsRead))
                .ToList(),
            result.UnreadCount,
            result.Page,
            result.PageSize,
            result.HasNextPage));
    }

    /// <summary>Quantidade de não lidas (leve, para polling).</summary>
    [HttpGet("unread-count")]
    [ProducesResponseType(typeof(UnreadCountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UnreadCount(CancellationToken cancellationToken)
    {
        var count = await getUnreadCountUseCase.ExecuteAsync(CurrentUserId, cancellationToken);
        return Ok(new UnreadCountResponse(count));
    }

    /// <summary>Marca uma notificação como lida (idempotente); inexistente ou de outro usuário é <c>404</c>.</summary>
    [HttpPost("{id:guid}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken)
    {
        var found = await markNotificationReadUseCase.ExecuteAsync(CurrentUserId, id, cancellationToken);
        return found ? NoContent() : NotFound();
    }

    /// <summary>Marca todas as não lidas do próprio usuário como lidas.</summary>
    [HttpPost("read-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        await markAllNotificationsReadUseCase.ExecuteAsync(CurrentUserId, cancellationToken);
        return NoContent();
    }
}

/// <summary>Item do feed; nunca contém o payload bruto nem ids de terceiros.</summary>
public sealed record NotificationItemResponse(
    Guid Id,
    string Type,
    string Text,
    string? Link,
    DateTimeOffset CreatedAt,
    bool IsRead);

/// <summary>Corpo do <c>200</c> de <c>GET /me/notifications</c> (sem <c>totalCount</c>).</summary>
public sealed record NotificationsResponse(
    IReadOnlyList<NotificationItemResponse> Items,
    int UnreadCount,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>Corpo do <c>200</c> de <c>GET /me/notifications/unread-count</c>.</summary>
public sealed record UnreadCountResponse(int UnreadCount);
