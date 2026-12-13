using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

public enum SetPaymentStatusOutcome
{
    Completed,
    ReservationNotFound,
    NotOrganizer,
    PaymentNotApplicable,
    ReservationNotConfirmed,
    OccurrenceCancelled,
}

/// <summary>Entrada de <see cref="SetPaymentStatusUseCase.ExecuteAsync"/> — <c>ActingUserId</c> sempre do claim do JWT.</summary>
public sealed record SetPaymentStatusInput(
    Guid MatchId,
    Guid OccurrenceId,
    Guid ReservationId,
    Guid ActingUserId,
    ReservationPaymentStatus Status);

public sealed record SetPaymentStatusResult(SetPaymentStatusOutcome Outcome, ReservationPaymentStatus? Status = null);

/// <summary>
/// O organizador marca ou reverte o pagamento (combinado fora do app) de um participante confirmado
/// (spec 0028, R1/R2/R5). Mesmo padrão do <see cref="ReviewReservationUseCase"/>: 404 e 403 em leitura
/// <c>AsNoTracking</c>; dentro da transação trava a ocorrência e confere cancelamento, aplicabilidade e
/// estado sob a trava; a escrita é um <c>UPDATE</c> condicional (<c>Id</c> e <c>Status = Confirmed</c>).
/// Só <c>PaymentStatus</c> e <c>PaymentUpdatedAt</c> mudam: <c>UpdatedAt</c> fica intocado porque o
/// "último desfecho" da reserva é ordenado por ele. Idempotente. Não notifica ninguém.
/// </summary>
public sealed class SetPaymentStatusUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IOccurrenceSeatGate occurrenceSeatGate,
    TimeProvider timeProvider)
{
    public async Task<SetPaymentStatusResult> ExecuteAsync(
        SetPaymentStatusInput input,
        CancellationToken cancellationToken)
    {
        var preInfo = await occurrenceInfoProvider.GetAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (preInfo is null)
        {
            return Failure(SetPaymentStatusOutcome.ReservationNotFound);
        }

        var ownerId = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.Id == input.ReservationId && reservation.OccurrenceId == input.OccurrenceId)
            .Select(reservation => (Guid?)reservation.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (ownerId is null)
        {
            return Failure(SetPaymentStatusOutcome.ReservationNotFound);
        }

        if (preInfo.OrganizerId != input.ActingUserId)
        {
            return Failure(SetPaymentStatusOutcome.NotOrganizer);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var info = await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (info is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(SetPaymentStatusOutcome.ReservationNotFound);
        }

        if (info.IsCancelled)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(SetPaymentStatusOutcome.OccurrenceCancelled);
        }

        if (info.IsFree || ownerId == info.OrganizerId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(SetPaymentStatusOutcome.PaymentNotApplicable);
        }

        var now = timeProvider.GetUtcNow();
        var affected = await dbContext.Set<MatchReservation>()
            .Where(reservation => reservation.Id == input.ReservationId
                && reservation.Status == MatchReservationStatus.Confirmed)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(reservation => reservation.PaymentStatus, input.Status)
                    .SetProperty(reservation => reservation.PaymentUpdatedAt, now),
                cancellationToken);

        if (affected != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(SetPaymentStatusOutcome.ReservationNotConfirmed);
        }

        await transaction.CommitAsync(cancellationToken);
        return new SetPaymentStatusResult(SetPaymentStatusOutcome.Completed, input.Status);
    }

    private static SetPaymentStatusResult Failure(SetPaymentStatusOutcome outcome) => new(outcome);
}
