using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>
/// Implementação de <see cref="IReservationStatusLookup"/> (spec 0010, R10/R13).
/// Consultas só de leitura (<c>AsNoTracking</c>) sobre o <see cref="DbContext"/>
/// compartilhado; na edição da partida rodam depois da trava da ocorrência.
/// </summary>
public sealed class ReservationStatusLookup(DbContext dbContext) : IReservationStatusLookup
{
    public async Task<ActiveReservationStatus?> GetStatusAsync(
        Guid userId,
        Guid occurrenceId,
        CancellationToken cancellationToken)
    {
        // O índice único parcial garante no máximo uma reserva ativa por
        // (usuário, ocorrência).
        var status = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == userId
                && reservation.OccurrenceId == occurrenceId
                && (reservation.Status == MatchReservationStatus.Pending
                    || reservation.Status == MatchReservationStatus.Confirmed))
            .Select(reservation => (MatchReservationStatus?)reservation.Status)
            .FirstOrDefaultAsync(cancellationToken);

        return status switch
        {
            MatchReservationStatus.Confirmed => ActiveReservationStatus.Confirmed,
            MatchReservationStatus.Pending => ActiveReservationStatus.Pending,
            _ => null,
        };
    }

    public Task<bool> HasConfirmedOtherThanAsync(Guid occurrenceId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .AnyAsync(
                reservation => reservation.OccurrenceId == occurrenceId
                    && reservation.Status == MatchReservationStatus.Confirmed
                    && reservation.UserId != userId,
                cancellationToken);
}
