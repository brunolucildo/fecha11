using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="CancelMatchUseCase"/> (R9, R10 — spec 0006, fatia 2).</summary>
public enum CancelMatchOutcome
{
    Cancelled,
    NotFound,
    Forbidden,
    SeriesScopeRequired,
}

/// <summary>Dados de entrada de <see cref="CancelMatchUseCase.ExecuteAsync"/> — <c>OrganizerId</c> sempre do claim do JWT (R10).</summary>
public sealed record CancelMatchInput(Guid MatchId, Guid OrganizerId);

/// <summary>Resultado de <see cref="CancelMatchUseCase.ExecuteAsync"/>.</summary>
public sealed class CancelMatchResult
{
    private CancelMatchResult(CancelMatchOutcome outcome, Match? match, MatchOccurrence? occurrence)
    {
        Outcome = outcome;
        Match = match;
        Occurrence = occurrence;
    }

    public CancelMatchOutcome Outcome { get; }

    public Match? Match { get; }

    public MatchOccurrence? Occurrence { get; }

    public static CancelMatchResult Cancelled(Match match, MatchOccurrence occurrence) =>
        new(CancelMatchOutcome.Cancelled, match, occurrence);

    public static CancelMatchResult NotFound() => new(CancelMatchOutcome.NotFound, null, null);

    public static CancelMatchResult Forbidden() => new(CancelMatchOutcome.Forbidden, null, null);

    public static CancelMatchResult SeriesScopeRequired() => new(CancelMatchOutcome.SeriesScopeRequired, null, null);
}

/// <summary>
/// Caso de uso de cancelamento de partida (R9, R10 — spec 0006, fatia 2).
/// Simples por natureza (plano): carrega <see cref="Match"/> +
/// <see cref="MatchOccurrence"/>, checa organizador (<c>403</c> se não
/// bater), seta os dois <c>Status = Cancelled</c> na mesma
/// <c>SaveChangesAsync</c> — idempotente (chamar de novo numa partida já
/// cancelada não tem efeito adicional, mas continua devolvendo sucesso),
/// inclusive quando a ocorrência já começou/passou (cancelar depois do
/// horário é permitido, diferente de editar).
///
/// Concorrência com reservas (spec 0010, D7): a leitura inicial é
/// <c>AsNoTracking</c>; dentro de uma transação, a trava da ocorrência
/// (<see cref="IOccurrenceSeatGate.LockOccurrenceAsync"/>) é a primeira
/// operação e só então as entidades são carregadas com tracking, de modo que o
/// cancelamento serializa com pedidos de reserva e edições. Reservas e
/// <c>ConfirmedCount</c> permanecem como estão (sem efeito colateral).
/// </summary>
public sealed class CancelMatchUseCase(
    DbContext dbContext,
    IOccurrenceSeatGate occurrenceSeatGate,
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public async Task<CancelMatchResult> ExecuteAsync(CancelMatchInput input, CancellationToken cancellationToken)
    {
        // Leitura inicial sem tracking: nada é rastreado antes da trava.
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return CancelMatchResult.NotFound();
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return CancelMatchResult.Forbidden();
        }

        // Spec 0014: com mais de uma ocorrência o escopo (data ou série) é explícito.
        if (await MatchSeriesGuard.HasMultipleOccurrencesAsync(dbContext, input.MatchId, cancellationToken))
        {
            return CancelMatchResult.SeriesScopeRequired();
        }

        var currentOccurrence = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.MatchId == input.MatchId, cancellationToken);
        if (currentOccurrence is null)
        {
            return CancelMatchResult.NotFound();
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Primeiro passo na transação: a trava. Só depois disso o primeiro
        // carregamento com tracking.
        if (await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, currentOccurrence.Id, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CancelMatchResult.NotFound();
        }

        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        var occurrence = await dbContext.Set<MatchOccurrence>()
            .FirstOrDefaultAsync(o => o.Id == currentOccurrence.Id, cancellationToken);
        if (match is null || occurrence is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CancelMatchResult.NotFound();
        }

        // Idempotente (R9): se já cancelada, não altera nada além de
        // devolver sucesso de novo.
        if (match.Status != MatchStatus.Cancelled || occurrence.Status != MatchOccurrenceStatus.Cancelled)
        {
            var notifies = occurrence.Status == MatchOccurrenceStatus.Active
                && occurrence.StartsAt > timeProvider.GetUtcNow();

            match.Status = MatchStatus.Cancelled;
            occurrence.Status = MatchOccurrenceStatus.Cancelled;

            // Spec 0018 R6: só com mudança real e jogo futuro; confirmados e
            // pendentes lidos sob a trava, gravados na mesma transação.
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

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return CancelMatchResult.Cancelled(match, occurrence);
    }
}
