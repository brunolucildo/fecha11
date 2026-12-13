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
        // Uma consulta: o histórico do usuário na ocorrência é pequeno (no máximo
        // uma reserva Pending/Confirmed, garantida pelo índice único parcial, e
        // uma Waitlisted, garantida pela checagem sob a trava; as demais são
        // estados terminais). Mais recente primeiro, por UpdatedAt.
        var reservations = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == userId && reservation.OccurrenceId == occurrenceId)
            .OrderByDescending(reservation => reservation.UpdatedAt)
            .ThenByDescending(reservation => reservation.Id)
            .Select(reservation => new { reservation.Id, reservation.Status, reservation.PaymentStatus })
            .ToListAsync(cancellationToken);

        var active = reservations.FirstOrDefault(
            reservation => reservation.Status is MatchReservationStatus.Pending or MatchReservationStatus.Confirmed);
        if (active is not null)
        {
            var activeStatus = active.Status == MatchReservationStatus.Confirmed
                ? ActiveReservationStatus.Confirmed
                : ActiveReservationStatus.Pending;
            MyPaymentStatus? payment = active.Status == MatchReservationStatus.Confirmed
                ? (active.PaymentStatus == ReservationPaymentStatus.Paid ? MyPaymentStatus.Paid : MyPaymentStatus.Pending)
                : null;
            return new MyReservationInfo(active.Id, activeStatus, null, payment);
        }

        var waitlisted = reservations.FirstOrDefault(
            reservation => reservation.Status == MatchReservationStatus.Waitlisted);
        if (waitlisted is not null)
        {
            return new MyReservationInfo(waitlisted.Id, ActiveReservationStatus.Waitlisted, null);
        }

        // Sem reserva vigente: só interessa o desfecho da mais recente.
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
