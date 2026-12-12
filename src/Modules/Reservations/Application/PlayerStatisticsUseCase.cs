using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>Quantidade de jogos por categoria esportiva ou nível de competição.</summary>
public sealed record StatisticsCount(string Id, int Count);

/// <summary>
/// Estatísticas derivadas de um jogador (spec 0022). <see cref="TotalPlayed"/>, <see cref="ByCategory"/> e
/// <see cref="ByLevel"/> contam ocorrências (jogos); <see cref="Organized"/> conta partidas.
/// </summary>
public sealed record PlayerStatistics(
    int TotalPlayed,
    IReadOnlyList<StatisticsCount> ByCategory,
    IReadOnlyList<StatisticsCount> ByLevel,
    int Organized,
    int LongestStreak);

/// <summary>
/// Calcula as estatísticas na leitura, sem persistência (ADR 0026). Jogo = reserva <c>Confirmed</c> em ocorrência
/// encerrada e não cancelada (partida e ocorrência). Sequência = maior corrida de jogos consecutivos da mesma série
/// (ocorrências encerradas e não canceladas em ordem de início); uma data encerrada em que o usuário não ficou
/// <c>Confirmed</c> quebra a corrida e uma data cancelada é ignorada. Organizadas independe de reserva.
/// </summary>
public sealed class PlayerStatisticsUseCase(
    DbContext dbContext,
    IPlayerStatisticsSource source,
    TimeProvider timeProvider)
{
    public async Task<PlayerStatistics> ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var confirmedIds = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == userId && reservation.Status == MatchReservationStatus.Confirmed)
            .Select(reservation => reservation.OccurrenceId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var played = await source.GetPlayedAsync(confirmedIds, now, cancellationToken);
        var organized = await source.CountOrganizedAsync(userId, now, cancellationToken);

        var playedIds = played.Select(p => p.OccurrenceId).ToHashSet();
        var series = await source.GetEndedOccurrencesByMatchAsync(
            played.Select(p => p.MatchId).Distinct().ToList(),
            now,
            cancellationToken);

        return new PlayerStatistics(
            played.Count,
            Group(played.Select(p => p.SportCategoryId)),
            Group(played.Select(p => p.CompetitionLevelId)),
            organized,
            series.Values.Select(occurrences => LongestRun(occurrences, playedIds)).DefaultIfEmpty(0).Max());
    }

    private static IReadOnlyList<StatisticsCount> Group(IEnumerable<string> ids) =>
        ids.GroupBy(id => id)
            .Select(group => new StatisticsCount(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToList();

    private static int LongestRun(IReadOnlyList<Guid> occurrences, IReadOnlySet<Guid> playedIds)
    {
        var best = 0;
        var current = 0;
        foreach (var id in occurrences)
        {
            current = playedIds.Contains(id) ? current + 1 : 0;
            best = Math.Max(best, current);
        }

        return best;
    }
}
