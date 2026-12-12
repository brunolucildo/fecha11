using Fecha11.Modules.Achievements.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Achievements.Application;

/// <summary>Um emblema do catálogo no estado do usuário.</summary>
public sealed record UserBadgeView(BadgeDefinition Badge, bool Unlocked, DateTimeOffset? UnlockedAt);

/// <summary>
/// "Meus emblemas" (spec 0023): lê as estatísticas, concede o que o usuário já merece e devolve o catálogo
/// inteiro (bloqueados visíveis). A concessão acontece ao abrir o perfil (decisão do responsável: sem job nem
/// evento) e é idempotente. Cada concessão é um <c>INSERT … ON CONFLICT (UserId, BadgeId) DO NOTHING</c> dentro de
/// uma transação explícita: duas chamadas concorrentes nunca duplicam e só quem inseriu é considerado "novo".
/// Os emblemas realmente inseridos geram <b>uma</b> notificação <c>BadgeUnlocked</c> (agregada quando são vários),
/// no mesmo <c>SaveChanges</c> da concessão: ou grava tudo ou nada. Emblema desbloqueado é permanente (cancelamento retroativo não o revoga).
/// </summary>
public sealed class EvaluateBadgesUseCase(
    DbContext dbContext,
    IPlayerStatisticsReader statisticsReader,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<UserBadgeView>> ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var unlockedIds = await LoadUnlockedIdsAsync(userId, cancellationToken);
        var pending = BadgeCatalog.All.Where(badge => !unlockedIds.Contains(badge.Id)).ToList();

        if (pending.Count > 0)
        {
            var stats = await statisticsReader.GetAsync(userId, cancellationToken);
            var eligible = pending.Where(badge => Meets(badge, stats)).ToList();
            if (eligible.Count > 0)
            {
                await GrantAsync(userId, eligible, cancellationToken);
            }
        }

        var unlocked = await dbContext.Set<UserBadge>()
            .AsNoTracking()
            .Where(badge => badge.UserId == userId)
            .ToDictionaryAsync(badge => badge.BadgeId, badge => badge.UnlockedAt, cancellationToken);

        return BadgeCatalog.All
            .Select(badge => unlocked.TryGetValue(badge.Id, out var at)
                ? new UserBadgeView(badge, true, at)
                : new UserBadgeView(badge, false, null))
            .ToList();
    }

    internal static bool Meets(BadgeDefinition badge, PlayerStatisticsSnapshot stats) => badge.Metric switch
    {
        BadgeMetric.Played => stats.TotalPlayed >= badge.Threshold,
        BadgeMetric.Organized => stats.Organized >= badge.Threshold,
        BadgeMetric.Streak => stats.LongestStreak >= badge.Threshold,
        _ => false,
    };

    private async Task<HashSet<string>> LoadUnlockedIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        (await dbContext.Set<UserBadge>()
            .AsNoTracking()
            .Where(badge => badge.UserId == userId)
            .Select(badge => badge.BadgeId)
            .ToListAsync(cancellationToken)).ToHashSet();

    /// <summary>Concede os emblemas dentro de uma transação e devolve os ids realmente inseridos por esta chamada.</summary>
    private async Task<IReadOnlyList<string>> GrantAsync(
        Guid userId,
        IReadOnlyList<BadgeDefinition> eligible,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var inserted = new List<string>();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        foreach (var badge in eligible)
        {
            var rows = await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "UserBadges" ("Id", "UserId", "BadgeId", "UnlockedAt")
                VALUES ({Guid.NewGuid()}, {userId}, {badge.Id}, {now})
                ON CONFLICT ("UserId", "BadgeId") DO NOTHING
                """,
                cancellationToken);
            if (rows == 1)
            {
                inserted.Add(badge.Id);
            }
        }

        PublishNotification(userId, inserted);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    /// <summary>Uma notificação por avaliação: com um emblema leva o <c>badgeId</c>; com vários, só a contagem.</summary>
    private void PublishNotification(Guid userId, IReadOnlyList<string> insertedIds)
    {
        if (insertedIds.Count == 0)
        {
            return;
        }

        var data = insertedIds.Count == 1
            ? new Dictionary<string, string> { [NotificationDataKeys.BadgeId] = insertedIds[0] }
            : new Dictionary<string, string> { [NotificationDataKeys.BadgeCount] = insertedIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) };

        notificationPublisher.Publish(new NotificationRequest(
            NotificationTypes.BadgeUnlocked,
            userId,
            null,
            null,
            null,
            data));
    }
}
