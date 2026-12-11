using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="CancelOccurrenceUseCase"/> (spec 0014, R5).</summary>
public enum CancelOccurrenceOutcome
{
    Cancelled,
    NotFound,
    Forbidden,
}

/// <summary>Entrada de <see cref="CancelOccurrenceUseCase.ExecuteAsync"/>; <c>OrganizerId</c> sempre do claim do JWT.</summary>
public sealed record CancelOccurrenceInput(Guid MatchId, Guid OccurrenceId, Guid OrganizerId);

/// <summary>Resultado de <see cref="CancelOccurrenceUseCase.ExecuteAsync"/>.</summary>
public sealed class CancelOccurrenceResult
{
    private CancelOccurrenceResult(CancelOccurrenceOutcome outcome, Match? match, MatchOccurrence? occurrence)
    {
        Outcome = outcome;
        Match = match;
        Occurrence = occurrence;
    }

    public CancelOccurrenceOutcome Outcome { get; }

    public Match? Match { get; }

    public MatchOccurrence? Occurrence { get; }

    public static CancelOccurrenceResult Cancelled(Match match, MatchOccurrence occurrence) =>
        new(CancelOccurrenceOutcome.Cancelled, match, occurrence);

    public static CancelOccurrenceResult Failed(CancelOccurrenceOutcome outcome) => new(outcome, null, null);
}

/// <summary>
/// Cancelamento de uma única ocorrência (spec 0014, R5). Idempotente e permitido
/// também depois do início. Como pode escrever no <see cref="Match"/> (vira
/// <c>Cancelled</c> quando todas as ocorrências ficam canceladas), trava todas
/// as ocorrências da partida (<see cref="MatchOccurrenceLocking"/>) como
/// primeiro passo da transação. Reservas e <c>ConfirmedCount</c> não mudam.
/// </summary>
public sealed class CancelOccurrenceUseCase(
    DbContext dbContext,
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public async Task<CancelOccurrenceResult> ExecuteAsync(CancelOccurrenceInput input, CancellationToken cancellationToken)
    {
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return CancelOccurrenceResult.Failed(CancelOccurrenceOutcome.NotFound);
        }

        var occurrenceExists = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .AnyAsync(o => o.Id == input.OccurrenceId && o.MatchId == input.MatchId, cancellationToken);
        if (!occurrenceExists)
        {
            return CancelOccurrenceResult.Failed(CancelOccurrenceOutcome.NotFound);
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return CancelOccurrenceResult.Failed(CancelOccurrenceOutcome.Forbidden);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        await dbContext.LockMatchOccurrencesAsync(input.MatchId, cancellationToken);

        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        var occurrences = await dbContext.Set<MatchOccurrence>()
            .Where(o => o.MatchId == input.MatchId)
            .ToListAsync(cancellationToken);
        var occurrence = occurrences.FirstOrDefault(o => o.Id == input.OccurrenceId);
        if (match is null || occurrence is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CancelOccurrenceResult.Failed(CancelOccurrenceOutcome.NotFound);
        }

        // Spec 0018 R6: a 2ª chamada (já cancelada) e jogo já realizado não notificam.
        var notifies = occurrence.Status == MatchOccurrenceStatus.Active
            && occurrence.StartsAt > timeProvider.GetUtcNow();

        occurrence.Status = MatchOccurrenceStatus.Cancelled;

        if (notifies)
        {
            await MatchNotifications.PublishAsync(
                recipientsLookup,
                notificationPublisher,
                NotificationTypes.MatchCancelled,
                match.OrganizerId,
                match.Id,
                [occurrence.Id],
                MatchNotifications.ConfirmedAndPending,
                includeCount: false,
                cancellationToken);
        }

        if (occurrences.All(o => o.Status == MatchOccurrenceStatus.Cancelled))
        {
            match.Status = MatchStatus.Cancelled;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return CancelOccurrenceResult.Cancelled(match, occurrence);
    }
}
