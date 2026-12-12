using Fecha11.Shared.Contracts.Reservations;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>Implementação de <see cref="IPlayerStatisticsReader"/> (spec 0023): reaproveita o cálculo da spec 0022.</summary>
public sealed class PlayerStatisticsReader(PlayerStatisticsUseCase useCase) : IPlayerStatisticsReader
{
    public async Task<PlayerStatisticsSnapshot> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var stats = await useCase.ExecuteAsync(userId, cancellationToken);
        return new PlayerStatisticsSnapshot(stats.TotalPlayed, stats.Organized, stats.LongestStreak);
    }
}
