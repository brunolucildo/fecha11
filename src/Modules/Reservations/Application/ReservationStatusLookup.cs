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
    public async Task<MyReservationInfo> GetMyReservationAsync(
        Guid userId,
        Guid occurrenceId,
        CancellationToken cancellationToken)
    {
        // Uma consulta: o histórico do usuário na ocorrência é pequeno (o índice
        // único parcial permite no máximo uma reserva ativa; as demais são
        // estados terminais). Mais recente primeiro, por UpdatedAt.
        var reservations = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == userId && reservation.OccurrenceId == occurrenceId)
            .OrderByDescending(reservation => reservation.UpdatedAt)
            .ThenByDescending(reservation => reservation.Id)
            .Select(reservation => new { reservation.Id, reservation.Status })
            .ToListAsync(cancellationToken);

        var active = reservations.FirstOrDefault(
            reservation => reservation.Status is MatchReservationStatus.Pending or MatchReservationStatus.Confirmed);
        if (active is not null)
        {
            var activeStatus = active.Status == MatchReservationStatus.Confirmed
                ? ActiveReservationStatus.Confirmed
                : ActiveReservationStatus.Pending;
            return new MyReservationInfo(active.Id, activeStatus, null);
        }

        // Sem reserva ativa: só interessa o desfecho da mais recente.
        ReservationOutcome? lastOutcome = reservations.FirstOrDefault()?.Status switch
        {
            MatchReservationStatus.Rejected => ReservationOutcome.Rejected,
            MatchReservationStatus.Removed => ReservationOutcome.Removed,
            _ => null,
        };

        return new MyReservationInfo(null, null, lastOutcome);
    }

    public Task<bool> HasConfirmedOtherThanAsync(Guid occurrenceId, Guid userId, CancellationToken cancellationToken) =>
        dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .AnyAsync(
                reservation => reservation.OccurrenceId == occurrenceId
                    && reservation.Status == MatchReservationStatus.Confirmed
                    && reservation.UserId != userId,
                cancellationToken);

    public async Task<IReadOnlySet<Guid>> GetOccurrencesWithConfirmedOtherThanAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var withConfirmed = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => occurrenceIds.Contains(reservation.OccurrenceId)
                && reservation.Status == MatchReservationStatus.Confirmed
                && reservation.UserId != userId)
            .Select(reservation => reservation.OccurrenceId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return withConfirmed.ToHashSet();
    }
}
