using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="UpdateOccurrenceUseCase"/> (spec 0014, R1/R5).</summary>
public enum UpdateOccurrenceOutcome
{
    Updated,
    NotFound,
    Forbidden,
    ValidationFailed,
    MatchCancelled,
    OccurrenceCancelled,
    OccurrenceAlreadyStarted,
    CapacityBelowConfirmed,
    PrefilledSlotsExceedCapacity,
    MatchFrozen,
}

/// <summary>Entrada de <see cref="UpdateOccurrenceUseCase.ExecuteAsync"/>; <c>OrganizerId</c> sempre do claim do JWT.</summary>
public sealed record UpdateOccurrenceInput(
    Guid MatchId,
    Guid OccurrenceId,
    Guid OrganizerId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalCapacity,
    int MinimumPlayers,
    int? PrefilledSlots = null);

/// <summary>Resultado de <see cref="UpdateOccurrenceUseCase.ExecuteAsync"/>.</summary>
public sealed class UpdateOccurrenceResult
{
    private UpdateOccurrenceResult(
        UpdateOccurrenceOutcome outcome,
        MatchOccurrence? occurrence,
        IReadOnlyList<MatchValidationError> errors,
        int? limit = null)
    {
        Outcome = outcome;
        Occurrence = occurrence;
        Errors = errors;
        Limit = limit;
    }

    public UpdateOccurrenceOutcome Outcome { get; }

    public MatchOccurrence? Occurrence { get; }

    public IReadOnlyList<MatchValidationError> Errors { get; }

    /// <summary>
    /// Em <see cref="UpdateOccurrenceOutcome.PrefilledSlotsExceedCapacity"/>, o máximo de
    /// <c>prefilledSlots</c> aceito agora; em <see cref="UpdateOccurrenceOutcome.CapacityBelowConfirmed"/>,
    /// a menor capacidade aceita agora (<c>ConfirmedCount + ExternalConfirmedCount</c>).
    /// </summary>
    public int? Limit { get; }

    public static UpdateOccurrenceResult Failed(UpdateOccurrenceOutcome outcome, int limit) =>
        new(outcome, null, [], limit);

    public static UpdateOccurrenceResult Updated(MatchOccurrence occurrence) =>
        new(UpdateOccurrenceOutcome.Updated, occurrence, []);

    public static UpdateOccurrenceResult Failed(UpdateOccurrenceOutcome outcome) => new(outcome, null, []);

    public static UpdateOccurrenceResult ValidationFailed(IReadOnlyList<MatchValidationError> errors) =>
        new(UpdateOccurrenceOutcome.ValidationFailed, null, errors);
}

/// <summary>
/// Edição de uma única ocorrência (spec 0014, R1/R5): só
/// <c>startsAt</c>/<c>endsAt</c>/<c>totalCapacity</c>/<c>minimumPlayers</c>/<c>prefilledSlots</c>,
/// nunca o <see cref="Match"/> nem outra ocorrência. Ordem: <c>404</c> (partida
/// ou ocorrência inexistente/de outra partida) → <c>403</c> → <c>400</c> →
/// transação com a trava só da ocorrência alvo (não escreve no <c>Match</c>) →
/// revalidação sob a trava (<c>match-cancelled</c>, <c>occurrence-cancelled</c>,
/// <c>occurrence-already-started</c>, <c>capacity-below-confirmed</c>,
/// <c>match-frozen</c>). Com confirmado além do organizador só a capacidade
/// muda (0006 R8), mais <c>prefilledSlots</c> (spec 0033, R7: opcional, fora do congelamento;
/// grava <c>ExternalConfirmedCount = prefilledSlots - 1</c> junto com a capacidade, exigindo
/// <c>capacidade &gt;= ConfirmedCount + externos</c> sob a trava; excesso de externos →
/// <c>PrefilledSlotsExceedCapacity</c>). <c>ConfirmedCount</c> nunca é tocado.
/// </summary>
public sealed class UpdateOccurrenceUseCase(
    DbContext dbContext,
    IOccurrenceSeatGate occurrenceSeatGate,
    IReservationStatusLookup reservationStatusLookup,
    TimeProvider timeProvider)
{
    public async Task<UpdateOccurrenceResult> ExecuteAsync(UpdateOccurrenceInput input, CancellationToken cancellationToken)
    {
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return UpdateOccurrenceResult.Failed(UpdateOccurrenceOutcome.NotFound);
        }

        var occurrenceExists = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .AnyAsync(o => o.Id == input.OccurrenceId && o.MatchId == input.MatchId, cancellationToken);
        if (!occurrenceExists)
        {
            return UpdateOccurrenceResult.Failed(UpdateOccurrenceOutcome.NotFound);
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return UpdateOccurrenceResult.Failed(UpdateOccurrenceOutcome.Forbidden);
        }

        var errors = MatchFieldValidation.ValidateOccurrence(
            input.StartsAt,
            input.EndsAt,
            input.TotalCapacity,
            input.MinimumPlayers,
            timeProvider,
            input.PrefilledSlots);
        if (errors.Count > 0)
        {
            return UpdateOccurrenceResult.ValidationFailed(errors);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, input.OccurrenceId, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateOccurrenceResult.Failed(UpdateOccurrenceOutcome.NotFound);
        }

        var now = timeProvider.GetUtcNow();

        var matchStatus = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.Id == input.MatchId)
            .Select(m => m.Status)
            .FirstAsync(cancellationToken);
        var occurrence = await dbContext.Set<MatchOccurrence>()
            .FirstOrDefaultAsync(o => o.Id == input.OccurrenceId, cancellationToken);
        if (occurrence is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateOccurrenceResult.Failed(UpdateOccurrenceOutcome.NotFound);
        }

        var rejection = await FindRejectionAsync(matchStatus, occurrence, input, now, cancellationToken);
        if (rejection.Outcome is { } outcome)
        {
            await transaction.RollbackAsync(cancellationToken);
            return rejection.Limit is { } limit
                ? UpdateOccurrenceResult.Failed(outcome, limit)
                : UpdateOccurrenceResult.Failed(outcome);
        }

        occurrence.StartsAt = input.StartsAt.ToUniversalTime();
        occurrence.EndsAt = input.EndsAt.ToUniversalTime();
        occurrence.TotalCapacity = input.TotalCapacity;
        occurrence.MinimumPlayers = input.MinimumPlayers;
        if (input.PrefilledSlots is { } prefilledSlots)
        {
            // Capacidade e externos saem no mesmo UPDATE (ADR 0036): o CHECK da soma vale ao fim do comando.
            occurrence.ExternalConfirmedCount = prefilledSlots - 1;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return UpdateOccurrenceResult.Updated(occurrence);
    }

    private async Task<(UpdateOccurrenceOutcome? Outcome, int? Limit)> FindRejectionAsync(
        MatchStatus matchStatus,
        MatchOccurrence occurrence,
        UpdateOccurrenceInput input,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (matchStatus == MatchStatus.Cancelled)
        {
            return (UpdateOccurrenceOutcome.MatchCancelled, null);
        }

        if (occurrence.Status == MatchOccurrenceStatus.Cancelled)
        {
            return (UpdateOccurrenceOutcome.OccurrenceCancelled, null);
        }

        if (occurrence.StartsAt <= now)
        {
            return (UpdateOccurrenceOutcome.OccurrenceAlreadyStarted, null);
        }

        // Valores finais sob a trava (spec 0033, R7): capacidade >= Confirmed + externos novos.
        var externalAfter = input.PrefilledSlots is { } prefilled ? prefilled - 1 : occurrence.ExternalConfirmedCount;
        if (input.TotalCapacity < occurrence.ConfirmedCount
            || (input.PrefilledSlots is null && input.TotalCapacity < occurrence.ConfirmedCount + externalAfter))
        {
            return (UpdateOccurrenceOutcome.CapacityBelowConfirmed, occurrence.ConfirmedCount + externalAfter);
        }

        if (input.TotalCapacity < occurrence.ConfirmedCount + externalAfter)
        {
            return (UpdateOccurrenceOutcome.PrefilledSlotsExceedCapacity, input.TotalCapacity - occurrence.ConfirmedCount + 1);
        }

        var changesFrozenFields = occurrence.StartsAt != input.StartsAt.ToUniversalTime()
            || occurrence.EndsAt != input.EndsAt.ToUniversalTime()
            || occurrence.MinimumPlayers != input.MinimumPlayers;

        return changesFrozenFields
            && await reservationStatusLookup.HasConfirmedOtherThanAsync(occurrence.Id, input.OrganizerId, cancellationToken)
            ? (UpdateOccurrenceOutcome.MatchFrozen, null)
            : (null, null);
    }
}
