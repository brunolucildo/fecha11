using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="CancelSeriesUseCase"/> (spec 0014, R4/R6).</summary>
public enum CancelSeriesOutcome
{
    Cancelled,
    NotFound,
    Forbidden,
}

/// <summary>Entrada de <see cref="CancelSeriesUseCase.ExecuteAsync"/>; <c>OrganizerId</c> sempre do claim do JWT.</summary>
public sealed record CancelSeriesInput(Guid MatchId, Guid OrganizerId, bool DryRun);

/// <summary>Resultado de <see cref="CancelSeriesUseCase.ExecuteAsync"/>.</summary>
public sealed class CancelSeriesResult
{
    private CancelSeriesResult(
        CancelSeriesOutcome outcome,
        bool dryRun,
        MatchStatus? matchStatus,
        IReadOnlyList<OccurrenceRef> cancelled)
    {
        Outcome = outcome;
        DryRun = dryRun;
        MatchStatus = matchStatus;
        Cancelled = cancelled;
    }

    public CancelSeriesOutcome Outcome { get; }

    public bool DryRun { get; }

    public MatchStatus? MatchStatus { get; }

    public IReadOnlyList<OccurrenceRef> Cancelled { get; }

    public static CancelSeriesResult Done(bool dryRun, MatchStatus matchStatus, IReadOnlyList<OccurrenceRef> cancelled) =>
        new(CancelSeriesOutcome.Cancelled, dryRun, matchStatus, cancelled);

    public static CancelSeriesResult Failed(CancelSeriesOutcome outcome) => new(outcome, false, null, []);
}

/// <summary>
/// Cancelamento da série (spec 0014, R4/R6): cancela todas as ocorrências
/// <c>Active</c> com <c>StartsAt &gt; now</c>; as passadas não mudam. O
/// <see cref="Match"/> só vira <c>Cancelled</c> quando todas as ocorrências ficam
/// canceladas. Trava todas as ocorrências (<see cref="MatchOccurrenceLocking"/>)
/// como primeiro passo; <c>now</c> é capturado uma vez depois da trava.
/// Idempotente (série já cancelada devolve lista vazia). Reservas e
/// <c>ConfirmedCount</c> não mudam. <c>dryRun</c> faz rollback.
/// </summary>
public sealed class CancelSeriesUseCase(
    DbContext dbContext,
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public async Task<CancelSeriesResult> ExecuteAsync(CancelSeriesInput input, CancellationToken cancellationToken)
    {
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return CancelSeriesResult.Failed(CancelSeriesOutcome.NotFound);
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return CancelSeriesResult.Failed(CancelSeriesOutcome.Forbidden);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        await dbContext.LockMatchOccurrencesAsync(input.MatchId, cancellationToken);

        var now = timeProvider.GetUtcNow();

        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        var occurrences = await dbContext.Set<MatchOccurrence>()
            .Where(o => o.MatchId == input.MatchId)
            .ToListAsync(cancellationToken);
        if (match is null || occurrences.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CancelSeriesResult.Failed(CancelSeriesOutcome.NotFound);
        }

        var toCancel = occurrences
            .Where(o => o.Status == MatchOccurrenceStatus.Active && o.StartsAt > now)
            .OrderBy(o => o.StartsAt)
            .ThenBy(o => o.Id)
            .ToList();

        foreach (var occurrence in toCancel)
        {
            occurrence.Status = MatchOccurrenceStatus.Cancelled;
        }

        if (occurrences.All(o => o.Status == MatchOccurrenceStatus.Cancelled))
        {
            match.Status = MatchStatus.Cancelled;
        }

        var cancelled = toCancel.Select(o => new OccurrenceRef(o.Id, o.StartsAt)).ToList();
        var matchStatus = match.Status;

        if (input.DryRun)
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        else
        {
            // Spec 0018 R6: 1 notificação por usuário por operação, só pelas datas
            // futuras realmente canceladas (toCancel já filtra Active e StartsAt > now).
            await MatchNotifications.PublishAsync(
                recipientsLookup,
                notificationPublisher,
                NotificationTypes.MatchCancelled,
                match.OrganizerId,
                match.Id,
                toCancel.Select(o => o.Id).ToList(),
                MatchNotifications.ConfirmedAndPending,
                includeCount: toCancel.Count > 1,
                cancellationToken);

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return CancelSeriesResult.Done(input.DryRun, matchStatus, cancelled);
    }
}
