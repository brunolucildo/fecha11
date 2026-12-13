using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Reservations.Application;

public enum JoinWaitlistOutcome
{
    Created,
    NotFound,
    OccurrenceClosed,
    AlreadyReserved,
    AlreadyWaitlisted,
    AgeNotAllowed,
    BirthDateRequired,
    SeatsAvailable,
}

/// <summary>Entrada de <see cref="JoinWaitlistUseCase.ExecuteAsync"/> — <c>UserId</c> sempre do claim do JWT.</summary>
public sealed record JoinWaitlistInput(Guid MatchId, Guid OccurrenceId, Guid UserId);

/// <summary>Resultado de <see cref="JoinWaitlistUseCase.ExecuteAsync"/>; <see cref="Reservation"/> só é não nula em <see cref="JoinWaitlistOutcome.Created"/>.</summary>
public sealed record JoinWaitlistResult(JoinWaitlistOutcome Outcome, MatchReservation? Reservation = null);

/// <summary>
/// Entrar na lista de espera de uma ocorrência lotada (spec 0017, R1/R2/R7).
/// Dentro da transação, o primeiro passo é travar a ocorrência (ADR 0014, item
/// 2); sob a trava vêm abertura, reserva ativa, espera já existente,
/// elegibilidade por idade e, por fim, a confirmação de que a ocorrência está
/// lotada. A fila é opt-in e vale nos dois modos de aprovação. Cria a reserva
/// <c>Waitlisted</c> sem consumir vaga. O índice único parcial não cobre
/// <c>Waitlisted</c>: a unicidade da espera depende da checagem sob a trava
/// (toda escrita em reservas da ocorrência passa por ela). A data de
/// nascimento é lida antes da transação, como na aprovação.
/// </summary>
public sealed class JoinWaitlistUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IOccurrenceSeatGate occurrenceSeatGate,
    IUserBirthDateLookup userBirthDateLookup,
    TimeProvider timeProvider,
    ILogger<JoinWaitlistUseCase> logger)
{
    public async Task<JoinWaitlistResult> ExecuteAsync(JoinWaitlistInput input, CancellationToken cancellationToken)
    {
        var preInfo = await occurrenceInfoProvider.GetAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (preInfo is null)
        {
            return Failure(JoinWaitlistOutcome.NotFound);
        }

        var birthDate = await userBirthDateLookup.GetBirthDateAsync(input.UserId, cancellationToken);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var info = await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (info is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(JoinWaitlistOutcome.NotFound);
        }

        if (!info.IsOpen)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(JoinWaitlistOutcome.OccurrenceClosed);
        }

        var existingStatuses = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == input.UserId
                && reservation.OccurrenceId == input.OccurrenceId
                && (reservation.Status == MatchReservationStatus.Pending
                    || reservation.Status == MatchReservationStatus.Confirmed
                    || reservation.Status == MatchReservationStatus.Waitlisted))
            .Select(reservation => reservation.Status)
            .ToListAsync(cancellationToken);

        if (existingStatuses.Any(status => status != MatchReservationStatus.Waitlisted))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(JoinWaitlistOutcome.AlreadyReserved);
        }

        if (existingStatuses.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(JoinWaitlistOutcome.AlreadyWaitlisted);
        }

        var age = ReservationAgeRules.Evaluate(birthDate, info.MinAge, info.MaxAge, info.StartsAt);
        if (age != AgeCheckResult.Allowed)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(age == AgeCheckResult.BirthDateRequired
                ? JoinWaitlistOutcome.BirthDateRequired
                : JoinWaitlistOutcome.AgeNotAllowed);
        }

        if (info.ConfirmedCount + info.ExternalConfirmedCount < info.TotalCapacity)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(JoinWaitlistOutcome.SeatsAvailable);
        }

        // Lido depois da trava: a ordem de CreatedAt segue a ordem de serialização (FIFO).
        var now = timeProvider.GetUtcNow();
        var reservation = new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = input.OccurrenceId,
            UserId = input.UserId,
            Status = MatchReservationStatus.Waitlisted,
            CreatedAt = now,
            UpdatedAt = now,
        };

        dbContext.Set<MatchReservation>().Add(reservation);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation(
            "Usuário {UserId} entrou na lista de espera da ocorrência {OccurrenceId} (reserva {ReservationId}).",
            input.UserId,
            input.OccurrenceId,
            reservation.Id);

        return new JoinWaitlistResult(JoinWaitlistOutcome.Created, reservation);
    }

    private static JoinWaitlistResult Failure(JoinWaitlistOutcome outcome) => new(outcome);
}
