using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>
/// Implementação de <see cref="IOccurrencePendingCountLookup"/> (spec 0012):
/// uma consulta agrupada por ocorrência, só leitura.
/// </summary>
public sealed class OccurrencePendingCountLookup(DbContext dbContext) : IOccurrencePendingCountLookup
{
    public async Task<IReadOnlyDictionary<Guid, int>> GetPendingCountsAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var ids = occurrenceIds.ToList();

        return await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.Status == MatchReservationStatus.Pending
                && ids.Contains(reservation.OccurrenceId))
            .GroupBy(reservation => reservation.OccurrenceId)
            .Select(group => new { OccurrenceId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.OccurrenceId, row => row.Count, cancellationToken);
    }
}
