using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Implementação de <see cref="IOccurrenceScheduleLookup"/> (spec 0018, R7): uma
/// consulta sem tracking que filtra pelo índice de <c>StartsAt</c>.
/// </summary>
public sealed class OccurrenceScheduleLookup(DbContext dbContext) : IOccurrenceScheduleLookup
{
    public async Task<IReadOnlyList<OccurrenceScheduleItem>> GetStartingBetweenAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken) =>
        await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.StartsAt > fromUtc
                && occurrence.StartsAt <= toUtc
                && occurrence.Status == MatchOccurrenceStatus.Active)
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.Status == MatchStatus.Active),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new OccurrenceScheduleItem(occurrence.Id, match.Id, occurrence.StartsAt))
            .ToListAsync(cancellationToken);
}
