using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>Implementação de <see cref="IReservationParticipantLookup"/> (spec 0027): uma consulta, sem tracking.</summary>
public sealed class ReservationParticipantLookup(DbContext dbContext) : IReservationParticipantLookup
{
    public async Task<ReservationParticipantInfo?> GetAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.Id == reservationId)
            .Select(reservation => new { reservation.OccurrenceId, reservation.UserId, reservation.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        ActiveReservationStatus? active = row.Status switch
        {
            MatchReservationStatus.Pending => ActiveReservationStatus.Pending,
            MatchReservationStatus.Confirmed => ActiveReservationStatus.Confirmed,
            MatchReservationStatus.Waitlisted => ActiveReservationStatus.Waitlisted,
            _ => null,
        };

        return new ReservationParticipantInfo(row.OccurrenceId, row.UserId, active);
    }
}
