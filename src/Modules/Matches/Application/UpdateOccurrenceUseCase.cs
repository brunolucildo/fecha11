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
    int MinimumPlayers);

/// <summary>Resultado de <see cref="UpdateOccurrenceUseCase.ExecuteAsync"/>.</summary>
public sealed class UpdateOccurrenceResult
{
    private UpdateOccurrenceResult(
        UpdateOccurrenceOutcome outcome,
        MatchOccurrence? occurrence,
        IReadOnlyList<MatchValidationError> errors)
    {
        Outcome = outcome;
        Occurrence = occurrence;
        Errors = errors;
    }

    public UpdateOccurrenceOutcome Outcome { get; }

    public MatchOccurrence? Occurrence { get; }

    public IReadOnlyList<MatchValidationError> Errors { get; }

    public static UpdateOccurrenceResult Updated(MatchOccurrence occurrence) =>
        new(UpdateOccurrenceOutcome.Updated, occurrence, []);

    public static UpdateOccurrenceResult Failed(UpdateOccurrenceOutcome outcome) => new(outcome, null, []);

    public static UpdateOccurrenceResult ValidationFailed(IReadOnlyList<MatchValidationError> errors) =>
        new(UpdateOccurrenceOutcome.ValidationFailed, null, errors);
}

/// <summary>
/// Edição de uma única ocorrência (spec 0014, R1/R5): só
/// <c>startsAt</c>/<c>endsAt</c>/<c>totalCapacity</c>/<c>minimumPlayers</c>,
/// nunca o <see cref="Match"/> nem outra ocorrência. Ordem: <c>404</c> (partida
/// ou ocorrência inexistente/de outra partida) → <c>403</c> → <c>400</c> →
/// transação com a trava só da ocorrência alvo (não escreve no <c>Match</c>) →
/// revalidação sob a trava (<c>match-cancelled</c>, <c>occurrence-cancelled</c>,
/// <c>occurrence-already-started</c>, <c>capacity-below-confirmed</c>,
/// <c>match-frozen</c>). Com confirmado além do organizador só a capacidade
/// muda (0006 R8). <c>ConfirmedCount</c> nunca é tocado.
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
            timeProvider);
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
        if (rejection is { } outcome)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateOccurrenceResult.Failed(outcome);
        }

        occurrence.StartsAt = input.StartsAt.ToUniversalTime();
        occurrence.EndsAt = input.EndsAt.ToUniversalTime();
        occurrence.TotalCapacity = input.TotalCapacity;
        occurrence.MinimumPlayers = input.MinimumPlayers;

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return UpdateOccurrenceResult.Updated(occurrence);
    }

    private async Task<UpdateOccurrenceOutcome?> FindRejectionAsync(
        MatchStatus matchStatus,
        MatchOccurrence occurrence,
        UpdateOccurrenceInput input,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (matchStatus == MatchStatus.Cancelled)
        {
            return UpdateOccurrenceOutcome.MatchCancelled;
        }

        if (occurrence.Status == MatchOccurrenceStatus.Cancelled)
        {
            return UpdateOccurrenceOutcome.OccurrenceCancelled;
        }

        if (occurrence.StartsAt <= now)
        {
            return UpdateOccurrenceOutcome.OccurrenceAlreadyStarted;
        }

        if (input.TotalCapacity < occurrence.ConfirmedCount)
        {
            return UpdateOccurrenceOutcome.CapacityBelowConfirmed;
        }

        var changesFrozenFields = occurrence.StartsAt != input.StartsAt.ToUniversalTime()
            || occurrence.EndsAt != input.EndsAt.ToUniversalTime()
            || occurrence.MinimumPlayers != input.MinimumPlayers;

        return changesFrozenFields
            && await reservationStatusLookup.HasConfirmedOtherThanAsync(occurrence.Id, input.OrganizerId, cancellationToken)
            ? UpdateOccurrenceOutcome.MatchFrozen
            : null;
    }
}
