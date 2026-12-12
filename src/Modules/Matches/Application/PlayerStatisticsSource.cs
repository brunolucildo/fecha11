using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Implementação de <see cref="IPlayerStatisticsSource"/> (spec 0022): consultas de leitura sem tracking,
/// em lote. "Encerrada" = <c>EndsAt &lt;= now</c>; "não cancelada" = ocorrência e partida <c>Active</c>.
/// </summary>
public sealed class PlayerStatisticsSource(DbContext dbContext) : IPlayerStatisticsSource
{
    public async Task<IReadOnlyList<PlayedOccurrence>> GetPlayedAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0)
        {
            return [];
        }

        var ids = occurrenceIds.Distinct().ToList();
        return await EndedActive(now)
            .Where(x => ids.Contains(x.Occurrence.Id))
            .Select(x => new PlayedOccurrence(x.Occurrence.Id, x.Match.Id, x.Match.SportCategoryId, x.Match.CompetitionLevelId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetEndedOccurrencesByMatchAsync(
        IReadOnlyCollection<Guid> matchIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (matchIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<Guid>>();
        }

        var ids = matchIds.Distinct().ToList();
        var rows = await EndedActive(now)
            .Where(x => ids.Contains(x.Match.Id))
            .OrderBy(x => x.Occurrence.StartsAt)
            .ThenBy(x => x.Occurrence.Id)
            .Select(x => new { MatchId = x.Match.Id, OccurrenceId = x.Occurrence.Id })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(row => row.MatchId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<Guid>)group.Select(row => row.OccurrenceId).ToList());
    }

    public Task<int> CountOrganizedAsync(Guid organizerId, DateTimeOffset now, CancellationToken cancellationToken) =>
        EndedActive(now)
            .Where(x => x.Match.OrganizerId == organizerId)
            .Select(x => x.Match.Id)
            .Distinct()
            .CountAsync(cancellationToken);

    private IQueryable<OccurrenceWithMatch> EndedActive(DateTimeOffset now) =>
        dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.EndsAt <= now && occurrence.Status == MatchOccurrenceStatus.Active)
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.Status == MatchStatus.Active),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new OccurrenceWithMatch { Occurrence = occurrence, Match = match });

    private sealed class OccurrenceWithMatch
    {
        public required MatchOccurrence Occurrence { get; init; }

        public required Match Match { get; init; }
    }
}
