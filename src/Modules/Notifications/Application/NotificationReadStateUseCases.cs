using Fecha11.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Contagem leve de não lidas, para polling (spec 0018, R9).</summary>
public sealed class GetUnreadCountUseCase(DbContext dbContext)
{
    public Task<int> ExecuteAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<Notification>()
            .CountAsync(notification => notification.UserId == userId && notification.ReadAt == null, cancellationToken);
}

/// <summary>
/// Marca uma notificação como lida (spec 0018, R10/R11). Idempotente; devolve
/// <c>false</c> quando não existe ou é de outro usuário (indistinguíveis).
/// </summary>
public sealed class MarkNotificationReadUseCase(DbContext dbContext, TimeProvider timeProvider)
{
    public async Task<bool> ExecuteAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var affected = await dbContext.Set<Notification>()
            .Where(notification => notification.Id == notificationId
                && notification.UserId == userId
                && notification.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.ReadAt, now), cancellationToken);

        return affected > 0
            || await dbContext.Set<Notification>()
                .AnyAsync(notification => notification.Id == notificationId && notification.UserId == userId, cancellationToken);
    }
}

/// <summary>Marca todas as não lidas do próprio usuário como lidas (spec 0018, R10/R11).</summary>
public sealed class MarkAllNotificationsReadUseCase(DbContext dbContext, TimeProvider timeProvider)
{
    public async Task ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        await dbContext.Set<Notification>()
            .Where(notification => notification.UserId == userId && notification.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.ReadAt, now), cancellationToken);
    }
}
