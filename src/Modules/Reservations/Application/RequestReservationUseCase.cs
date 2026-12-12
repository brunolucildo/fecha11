using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Reservations.Infrastructure;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Fecha11.Modules.Reservations.Application;

public enum RequestReservationOutcome
{
    Created,
    NotFound,
    OccurrenceClosed,
    AlreadyReserved,
    AlreadyWaitlisted,
    OccurrenceFull,
    AgeNotAllowed,
    BirthDateRequired,
}

/// <summary>
/// Entrada de <see cref="RequestReservationUseCase.ExecuteAsync"/> — <c>UserId</c> sempre do claim do JWT. Única
/// exceção: o convite de grupo do organizador (spec 0025, ADR 0029), que usa <c>ExecuteForGroupInviteAsync</c> com o
/// <c>UserId</c> de cada membro do grupo.
/// </summary>
public sealed record RequestReservationInput(Guid MatchId, Guid OccurrenceId, Guid UserId);

/// <summary>Resultado de <see cref="RequestReservationUseCase.ExecuteAsync"/>; <see cref="Reservation"/> só é não nula em <see cref="RequestReservationOutcome.Created"/>.</summary>
public sealed record RequestReservationResult(RequestReservationOutcome Outcome, MatchReservation? Reservation = null);

/// <summary>
/// Solicitar reserva numa ocorrência (spec 0010, R1–R8, D2/D5/D6). Modo
/// automático com vaga cria <c>Confirmed</c> e consome a vaga; manual cria
/// <c>Pending</c> sem consumir vaga.
///
/// As checagens antes da transação (existência, encerramento, duplicada,
/// idade) são só atalho. Dentro da transação, nos dois modos, o primeiro passo
/// é travar a ocorrência (<c>FOR NO KEY UPDATE</c>) e revalidar modo de
/// aprovação, faixa etária, abertura e ausência de espera do usuário
/// (<c>already-waitlisted</c>) <b>sob a trava</b>; só então o
/// <c>UPDATE</c> condicional do <see cref="IOccurrenceSeatGate"/> consome a
/// vaga e a reserva é inserida. O <c>CHECK</c> do banco é a última barreira.
///
/// Transação via <c>BeginTransactionAsync</c> direto, como
/// <c>RegisterUserUseCase</c>: o host não usa <c>EnableRetryOnFailure</c>. Se
/// retry for ligado, a unidade inteira precisa ir dentro de
/// <c>CreateExecutionStrategy().ExecuteAsync</c> (limpando o ChangeTracker a
/// cada tentativa), senão <c>BeginTransactionAsync</c> passa a lançar.
/// </summary>
public sealed class RequestReservationUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IOccurrenceSeatGate occurrenceSeatGate,
    IUserBirthDateLookup userBirthDateLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider,
    ILogger<RequestReservationUseCase> logger)
{
    public Task<RequestReservationResult> ExecuteAsync(
        RequestReservationInput input,
        CancellationToken cancellationToken) =>
        ExecuteCoreAsync(input, null, cancellationToken);

    /// <summary>
    /// Reserva em nome de um membro de grupo convidado pelo organizador (spec 0025): mesmas regras, trava e
    /// transação por chamada; a única diferença é a notificação (só <c>MatchGroupInvited</c> ao membro, nada ao
    /// organizador nem <c>ReservationApproved</c>).
    /// </summary>
    internal Task<RequestReservationResult> ExecuteForGroupInviteAsync(
        RequestReservationInput input,
        Guid organizerId,
        CancellationToken cancellationToken) =>
        ExecuteCoreAsync(input, organizerId, cancellationToken);

    private async Task<RequestReservationResult> ExecuteCoreAsync(
        RequestReservationInput input,
        Guid? invitedByOrganizerId,
        CancellationToken cancellationToken)
    {
        // Atalhos antes da transação (D5): todos com AsNoTracking e sem trava.
        var preInfo = await occurrenceInfoProvider.GetAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (preInfo is null)
        {
            return Failure(RequestReservationOutcome.NotFound);
        }

        if (!preInfo.IsOpen)
        {
            return Failure(RequestReservationOutcome.OccurrenceClosed);
        }

        if (await HasActiveReservationAsync(input, cancellationToken))
        {
            return Failure(RequestReservationOutcome.AlreadyReserved);
        }

        if (await HasWaitlistedReservationAsync(input, cancellationToken))
        {
            return Failure(RequestReservationOutcome.AlreadyWaitlisted);
        }

        var birthDate = await userBirthDateLookup.GetBirthDateAsync(input.UserId, cancellationToken);

        var preAge = ReservationAgeRules.Evaluate(birthDate, preInfo.MinAge, preInfo.MaxAge, preInfo.StartsAt);
        if (preAge != AgeCheckResult.Allowed)
        {
            return Failure(ToAgeOutcome(preAge));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Primeiro passo na transação: trava + leitura sob a trava.
        var info = await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (info is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(RequestReservationOutcome.NotFound);
        }

        if (!info.IsOpen)
        {
            return await RollbackAsClosedOrAlreadyReservedAsync(transaction, input, cancellationToken);
        }

        if (await HasWaitlistedReservationAsync(input, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(RequestReservationOutcome.AlreadyWaitlisted);
        }

        var age = ReservationAgeRules.Evaluate(birthDate, info.MinAge, info.MaxAge, info.StartsAt);
        if (age != AgeCheckResult.Allowed)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Failure(ToAgeOutcome(age));
        }

        if (info.IsAutomaticApproval)
        {
            var gate = await occurrenceSeatGate.TryConsumeAsync(input.OccurrenceId, cancellationToken);

            switch (gate)
            {
                case SeatGateResult.Granted:
                    break;
                case SeatGateResult.NotFound:
                    await transaction.RollbackAsync(cancellationToken);
                    return Failure(RequestReservationOutcome.NotFound);
                case SeatGateResult.Closed:
                    return await RollbackAsClosedOrAlreadyReservedAsync(transaction, input, cancellationToken);
                default:
                    // Full: se o mesmo usuário ganhou a última vaga em paralelo,
                    // a resposta correta é already-reserved, não occurrence-full.
                    await transaction.RollbackAsync(cancellationToken);
                    return await HasActiveReservationAsync(input, cancellationToken)
                        ? Failure(RequestReservationOutcome.AlreadyReserved)
                        : Failure(RequestReservationOutcome.OccurrenceFull);
            }
        }

        var now = timeProvider.GetUtcNow();
        var reservation = new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = input.OccurrenceId,
            UserId = input.UserId,
            Status = info.IsAutomaticApproval ? MatchReservationStatus.Confirmed : MatchReservationStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };

        dbContext.Set<MatchReservation>().Add(reservation);

        // Mesma transação e mesmo lote da reserva; se o catch abaixo limpar o
        // ChangeTracker, a notificação some junto.
        notificationPublisher.Publish(invitedByOrganizerId is { } organizerId
            ? new NotificationRequest(
                NotificationTypes.MatchGroupInvited,
                input.UserId,
                organizerId,
                input.MatchId,
                input.OccurrenceId,
                new Dictionary<string, string>
                {
                    [NotificationDataKeys.ReservationStatus] = info.IsAutomaticApproval
                        ? NotificationDataKeys.ReservationStatusConfirmed
                        : NotificationDataKeys.ReservationStatusPending,
                },
                $"match-group-invite:{input.OccurrenceId}:{input.UserId}")
            : info.IsAutomaticApproval
                ? new NotificationRequest(
                    NotificationTypes.ReservationApproved,
                    input.UserId,
                    null,
                    input.MatchId,
                    input.OccurrenceId,
                    null)
                : new NotificationRequest(
                    NotificationTypes.ReservationRequested,
                    info.OrganizerId,
                    input.UserId,
                    input.MatchId,
                    input.OccurrenceId,
                    null));

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsActiveReservationViolation(exception))
        {
            // Mesma pessoa em duas requisições simultâneas: passou pelo atalho,
            // mas o índice único parcial rejeita a segunda. O rollback também
            // desfaz a vaga consumida acima. Filtrado pelo nome do índice (não
            // qualquer 23505). 23514 (CHECK) não é mapeado de propósito: é a
            // última barreira e, se disparar, é bug que deve virar 500.
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return Failure(RequestReservationOutcome.AlreadyReserved);
        }

        await transaction.CommitAsync(cancellationToken);

        // Fora da transação (OBSERVABILITY.md): só ids, nunca PII.
        logger.LogInformation(
            "Reserva {ReservationId} criada com status {Status} para o usuário {UserId} na ocorrência {OccurrenceId}.",
            reservation.Id,
            reservation.Status,
            input.UserId,
            input.OccurrenceId);

        return new RequestReservationResult(RequestReservationOutcome.Created, reservation);
    }

    private async Task<RequestReservationResult> RollbackAsClosedOrAlreadyReservedAsync(
        IDbContextTransaction transaction,
        RequestReservationInput input,
        CancellationToken cancellationToken)
    {
        await transaction.RollbackAsync(cancellationToken);

        return await HasActiveReservationAsync(input, cancellationToken)
            ? Failure(RequestReservationOutcome.AlreadyReserved)
            : Failure(RequestReservationOutcome.OccurrenceClosed);
    }

    private Task<bool> HasActiveReservationAsync(RequestReservationInput input, CancellationToken cancellationToken) =>
        dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .AnyAsync(
                reservation => reservation.UserId == input.UserId
                    && reservation.OccurrenceId == input.OccurrenceId
                    && (reservation.Status == MatchReservationStatus.Pending
                        || reservation.Status == MatchReservationStatus.Confirmed),
                cancellationToken);

    private Task<bool> HasWaitlistedReservationAsync(RequestReservationInput input, CancellationToken cancellationToken) =>
        dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .AnyAsync(
                reservation => reservation.UserId == input.UserId
                    && reservation.OccurrenceId == input.OccurrenceId
                    && reservation.Status == MatchReservationStatus.Waitlisted,
                cancellationToken);

    private static bool IsActiveReservationViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: MatchReservationConfiguration.ActiveReservationIndexName,
        };

    private static RequestReservationOutcome ToAgeOutcome(AgeCheckResult result) =>
        result == AgeCheckResult.BirthDateRequired
            ? RequestReservationOutcome.BirthDateRequired
            : RequestReservationOutcome.AgeNotAllowed;

    private static RequestReservationResult Failure(RequestReservationOutcome outcome) => new(outcome);
}
