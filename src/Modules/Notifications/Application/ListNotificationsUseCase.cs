using Fecha11.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Notifications.Application;

public sealed record ListNotificationsInput(Guid UserId, int Page, int PageSize);

public sealed record ListNotificationsResult(
    IReadOnlyList<RenderedNotification> Items,
    int UnreadCount,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>
/// Feed de notificações do usuário (spec 0018, R9/R10), mais recentes primeiro.
/// Leitura pura, sem <c>totalCount</c>: <c>hasNextPage</c> vem de ler
/// <c>pageSize + 1</c>. Total de consultas por página: feed, não lidas, nomes e
/// ocorrências.
/// </summary>
public sealed class ListNotificationsUseCase(DbContext dbContext, NotificationRenderer renderer)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Teto de <c>page</c>: evita overflow de <c>(page - 1) * pageSize</c> em <c>int</c>.</summary>
    public const int MaxPage = 10_000;

    public async Task<ListNotificationsResult> ExecuteAsync(
        ListNotificationsInput input,
        CancellationToken cancellationToken)
    {
        var page = Math.Clamp(input.Page, 1, MaxPage);
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);

        var window = await dbContext.Set<Notification>()
            .AsNoTracking()
            .Where(notification => notification.UserId == input.UserId)
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);

        var unreadCount = await dbContext.Set<Notification>()
            .CountAsync(notification => notification.UserId == input.UserId && notification.ReadAt == null, cancellationToken);

        var items = await renderer.RenderAsync(window.Take(pageSize).ToList(), cancellationToken);

        return new ListNotificationsResult(items, unreadCount, page, pageSize, window.Count > pageSize);
    }
}
