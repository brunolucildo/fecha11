using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>
/// Implementação de <see cref="IOccurrenceRecipientsLookup"/> (spec 0018): uma
/// consulta em lote, <c>AsNoTracking</c>, sobre o <see cref="DbContext"/>
/// compartilhado.
/// </summary>
public sealed class OccurrenceRecipientsLookup(DbContext dbContext) : IOccurrenceRecipientsLookup
{
    public async Task<IReadOnlyList<OccurrenceRecipient>> GetRecipientsAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        IReadOnlyCollection<ActiveReservationStatus> statuses,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0 || statuses.Count == 0)
        {
            return [];
        }

        var wanted = statuses.Select(ToReservationStatus).ToList();

        var rows = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => occurrenceIds.Contains(reservation.OccurrenceId)
                && wanted.Contains(reservation.Status))
            .Select(reservation => new { reservation.OccurrenceId, reservation.UserId, reservation.Status })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new OccurrenceRecipient(row.OccurrenceId, row.UserId, ToActiveStatus(row.Status)))
            .ToList();
    }

    private static MatchReservationStatus ToReservationStatus(ActiveReservationStatus status) => status switch
    {
        ActiveReservationStatus.Pending => MatchReservationStatus.Pending,
        ActiveReservationStatus.Confirmed => MatchReservationStatus.Confirmed,
        _ => MatchReservationStatus.Waitlisted,
    };

    private static ActiveReservationStatus ToActiveStatus(MatchReservationStatus status) => status switch
    {
        MatchReservationStatus.Pending => ActiveReservationStatus.Pending,
        MatchReservationStatus.Confirmed => ActiveReservationStatus.Confirmed,
        _ => ActiveReservationStatus.Waitlisted,
    };
}
