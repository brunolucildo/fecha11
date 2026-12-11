using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Reservations.Application;

public enum ReviewReservationAction
{
    Approve,
    Reject,
    Cancel,
    Remove,
    Invite,
    Leave,
}

public enum ReviewReservationOutcome
{
    Completed,
    ReservationNotFound,
    NotOrganizer,
    NotReservationOwner,
    CannotRemoveOrganizer,
    ReservationNotPending,
    ReservationNotActive,
    ReservationNotConfirmed,
    ReservationNotWaitlisted,
    OccurrenceClosed,
    OccurrenceFull,
    AgeNotAllowed,
    BirthDateRequired,
}

/// <summary>Entrada de <see cref="ReviewReservationUseCase.ExecuteAsync"/> — <c>ActingUserId</c> sempre do claim do JWT.</summary>
public sealed record ReviewReservationInput(
    ReviewReservationAction Action,
    Guid MatchId,
    Guid OccurrenceId,
    Guid ReservationId,
    Guid ActingUserId);

/// <summary>Resultado de <see cref="ReviewReservationUseCase.ExecuteAsync"/>; <see cref="Status"/> só é não nulo em <see cref="ReviewReservationOutcome.Completed"/>.</summary>
public sealed record ReviewReservationResult(ReviewReservationOutcome Outcome, MatchReservationStatus? Status = null);

/// <summary>
/// Aprovar, rejeitar, cancelar ou remover uma reserva (spec 0011, R2–R11) e
/// convidar da lista de espera ou sair dela (spec 0017, R4–R6).
/// Só leituras <c>AsNoTracking</c> antes da transação (404/403). Dentro dela,
/// o primeiro passo é travar a ocorrência (mesmo lock da 0010); depois vêm
/// estado, abertura, idade (aprovar) e <c>TryConsume</c> (aprovar). A
/// transição é um <c>UPDATE</c> condicional (<c>Id</c> e <c>Status</c>
/// esperado) que exige 1 linha afetada; 0 linhas = o estado mudou sob a
/// trava. Rejeitar não toca <c>ConfirmedCount</c>. Aprovar não confere o modo
/// de aprovação atual da partida. Cancelar (dono) e remover (organizador)
/// liberam a vaga com <c>ReleaseAsync</c> quando a reserva estava
/// <c>Confirmed</c>; cancelar uma reserva já <c>Cancelled</c> é idempotente
/// (<c>Completed</c>, sem tocar o contador, mesmo com a ocorrência fechada).
/// Convidar (organizador) é o aprovar com estado esperado <c>Waitlisted</c>:
/// mesma idade, mesmo <c>TryConsume</c>, mesma transição condicional. Sair
/// (dono) leva <c>Waitlisted</c> a <c>Cancelled</c> sem checar a abertura da
/// ocorrência e sem tocar o contador (a espera não consome vaga).
/// Transação via <c>BeginTransactionAsync</c> direto, como
/// <see cref="RequestReservationUseCase"/>.
/// </summary>
public sealed class ReviewReservationUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IOccurrenceSeatGate occurrenceSeatGate,
    IUserBirthDateLookup userBirthDateLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider,
    ILogger<ReviewReservationUseCase> logger)
{
    public async Task<ReviewReservationResult> ExecuteAsync(
        ReviewReservationInput input,
        CancellationToken cancellationToken)
    {
        var preInfo = await occurrenceInfoProvider.GetAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (preInfo is null)
        {
            return Failure(ReviewReservationOutcome.ReservationNotFound);
        }

        var requesterId = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.Id == input.ReservationId && reservation.OccurrenceId == input.OccurrenceId)
            .Select(reservation => (Guid?)reservation.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        if (requesterId is null)
        {
            return Failure(ReviewReservationOutcome.ReservationNotFound);
        }

        if (input.Action is ReviewReservationAction.Cancel or ReviewReservationAction.Leave)
        {
            if (requesterId != input.ActingUserId)
            {
                return Failure(ReviewReservationOutcome.NotReservationOwner);
            }
        }
        else
        {
            if (preInfo.OrganizerId != input.ActingUserId)
            {
                return Failure(ReviewReservationOutcome.NotOrganizer);
            }

            if (input.Action == ReviewReservationAction.Remove && requesterId == preInfo.OrganizerId)
            {
                return Failure(ReviewReservationOutcome.CannotRemoveOrganizer);
            }
        }

        // Lida antes da transação (como na 0010); só é usada ao aprovar ou convidar.
        var birthDate = input.Action is ReviewReservationAction.Approve or ReviewReservationAction.Invite
            ? await userBirthDateLookup.GetBirthDateAsync(requesterId.Value, cancellationToken)
            : null;

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Primeiro passo na transação: trava + leitura sob a trava.
        var info = await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (info is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(ReviewReservationOutcome.ReservationNotFound);
        }

        var currentStatus = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.Id == input.ReservationId)
            .Select(reservation => (MatchReservationStatus?)reservation.Status)
            .FirstOrDefaultAsync(cancellationToken);

        if (currentStatus is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(ReviewReservationOutcome.ReservationNotFound);
        }

        var expected = currentStatus.Value;

        if (input.Action is ReviewReservationAction.Cancel or ReviewReservationAction.Leave
            && expected == MatchReservationStatus.Cancelled)
        {
            // Idempotente: vale mesmo com a ocorrência fechada; não toca o contador.
            await transaction.RollbackAsync(cancellationToken);
            return new ReviewReservationResult(ReviewReservationOutcome.Completed, MatchReservationStatus.Cancelled);
        }

        if (!IsExpectedStatus(input.Action, expected))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(InvalidStateOutcome(input.Action));
        }

        if (input.Action != ReviewReservationAction.Leave && !info.IsOpen)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(ReviewReservationOutcome.OccurrenceClosed);
        }

        var target = input.Action switch
        {
            ReviewReservationAction.Approve or ReviewReservationAction.Invite => MatchReservationStatus.Confirmed,
            ReviewReservationAction.Reject => MatchReservationStatus.Rejected,
            ReviewReservationAction.Cancel or ReviewReservationAction.Leave => MatchReservationStatus.Cancelled,
            _ => MatchReservationStatus.Removed,
        };

        if (input.Action is ReviewReservationAction.Approve or ReviewReservationAction.Invite)
        {
            var age = ReservationAgeRules.Evaluate(birthDate, info.MinAge, info.MaxAge, info.StartsAt);
            if (age != AgeCheckResult.Allowed)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Failure(age == AgeCheckResult.BirthDateRequired
                    ? ReviewReservationOutcome.BirthDateRequired
                    : ReviewReservationOutcome.AgeNotAllowed);
            }

            var gate = await occurrenceSeatGate.TryConsumeAsync(input.OccurrenceId, cancellationToken);
            if (gate != SeatGateResult.Granted)
            {
                await transaction.RollbackAsync(cancellationToken);
                return gate switch
                {
                    SeatGateResult.Full => Failure(ReviewReservationOutcome.OccurrenceFull),
                    SeatGateResult.Closed => Failure(ReviewReservationOutcome.OccurrenceClosed),
                    _ => Failure(ReviewReservationOutcome.ReservationNotFound),
                };
            }
        }

        var now = timeProvider.GetUtcNow();
        var affected = await dbContext.Set<MatchReservation>()
            .Where(reservation => reservation.Id == input.ReservationId
                && reservation.Status == expected)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(reservation => reservation.Status, target)
                    .SetProperty(reservation => reservation.UpdatedAt, now),
                cancellationToken);

        if (affected != 1)
        {
            // O estado mudou sob a trava: desfaz também a vaga consumida acima.
            await transaction.RollbackAsync(cancellationToken);
            return Failure(InvalidStateOutcome(input.Action));
        }

        if (ReleasesSeat(input.Action, expected))
        {
            var released = await occurrenceSeatGate.ReleaseAsync(input.OccurrenceId, cancellationToken);
            if (!released)
            {
                await transaction.RollbackAsync(cancellationToken);
                logger.LogError(
                    "ConfirmedCount da ocorrência {OccurrenceId} já era 0 ao liberar a vaga da reserva {ReservationId}; operação desfeita.",
                    input.OccurrenceId,
                    input.ReservationId);
                throw new InvalidOperationException(
                    $"Divergência de capacidade na ocorrência {input.OccurrenceId}: ConfirmedCount já era 0 com a reserva {input.ReservationId} Confirmed.");
            }
        }

        var notification = BuildNotification(input, expected, requesterId.Value, info.OrganizerId);
        if (notification is not null)
        {
            // A transição usou ExecuteUpdate (sem SaveChanges): só a linha de
            // Notification está rastreada aqui.
            notificationPublisher.Publish(notification);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        // Fora da transação (OBSERVABILITY.md): só ids, nunca PII.
        logger.LogInformation(
            "Reserva {ReservationId} da ocorrência {OccurrenceId} passou para {Status} por ação {Action} do usuário {ActingUserId}.",
            input.ReservationId,
            input.OccurrenceId,
            target,
            input.Action,
            input.ActingUserId);

        return new ReviewReservationResult(ReviewReservationOutcome.Completed, target);
    }

    /// <summary>
    /// Notificação da ação concluída (spec 0018). Cancelar reserva Pending e sair
    /// da espera não notificam; o organizador cancelando a própria não se notifica.
    /// </summary>
    private NotificationRequest? BuildNotification(
        ReviewReservationInput input,
        MatchReservationStatus previous,
        Guid requesterId,
        Guid organizerId)
    {
        NotificationRequest Create(string type, Guid recipientId, Guid actorId) =>
            new(type, recipientId, actorId, input.MatchId, input.OccurrenceId, null);

        return input.Action switch
        {
            ReviewReservationAction.Approve => Create(NotificationTypes.ReservationApproved, requesterId, input.ActingUserId),
            ReviewReservationAction.Reject => Create(NotificationTypes.ReservationRejected, requesterId, input.ActingUserId),
            ReviewReservationAction.Remove => Create(NotificationTypes.ReservationRemoved, requesterId, input.ActingUserId),
            ReviewReservationAction.Invite => Create(NotificationTypes.WaitlistInvited, requesterId, input.ActingUserId),
            ReviewReservationAction.Cancel when previous == MatchReservationStatus.Confirmed && requesterId != organizerId =>
                Create(NotificationTypes.ReservationCancelledByParticipant, organizerId, input.ActingUserId),
            _ => null,
        };
    }

    /// <summary>Estado de partida exigido por cada ação (R10).</summary>
    private static bool IsExpectedStatus(ReviewReservationAction action, MatchReservationStatus status) => action switch
    {
        ReviewReservationAction.Approve or ReviewReservationAction.Reject => status == MatchReservationStatus.Pending,
        ReviewReservationAction.Invite or ReviewReservationAction.Leave => status == MatchReservationStatus.Waitlisted,
        ReviewReservationAction.Cancel => status is MatchReservationStatus.Pending or MatchReservationStatus.Confirmed,
        _ => status == MatchReservationStatus.Confirmed,
    };

    /// <summary>Erro 409 devolvido quando o estado não é o exigido pela ação.</summary>
    private static ReviewReservationOutcome InvalidStateOutcome(ReviewReservationAction action) => action switch
    {
        ReviewReservationAction.Approve or ReviewReservationAction.Reject => ReviewReservationOutcome.ReservationNotPending,
        ReviewReservationAction.Cancel => ReviewReservationOutcome.ReservationNotActive,
        ReviewReservationAction.Invite or ReviewReservationAction.Leave => ReviewReservationOutcome.ReservationNotWaitlisted,
        _ => ReviewReservationOutcome.ReservationNotConfirmed,
    };

    /// <summary>Só sair de <c>Confirmed</c> (cancelar ou remover) devolve a vaga.</summary>
    private static bool ReleasesSeat(ReviewReservationAction action, MatchReservationStatus previous) =>
        previous == MatchReservationStatus.Confirmed
        && action is ReviewReservationAction.Cancel or ReviewReservationAction.Remove;

    private static ReviewReservationResult Failure(ReviewReservationOutcome outcome) => new(outcome);
}
