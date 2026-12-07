using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="CancelMatchUseCase"/> (R9, R10 — spec 0006, fatia 2).</summary>
public enum CancelMatchOutcome
{
    Cancelled,
    NotFound,
    Forbidden,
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
/// </summary>
public sealed class CancelMatchUseCase(DbContext dbContext)
{
    public async Task<CancelMatchResult> ExecuteAsync(CancelMatchInput input, CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (match is null)
        {
            return CancelMatchResult.NotFound();
        }

        if (match.OrganizerId != input.OrganizerId)
        {
            return CancelMatchResult.Forbidden();
        }

        var occurrence = await dbContext.Set<MatchOccurrence>()
            .FirstOrDefaultAsync(o => o.MatchId == input.MatchId, cancellationToken);
        if (occurrence is null)
        {
            return CancelMatchResult.NotFound();
        }

        // Idempotente (R9): se já cancelada, não altera nada além de
        // devolver sucesso de novo.
        if (match.Status != MatchStatus.Cancelled || occurrence.Status != MatchOccurrenceStatus.Cancelled)
        {
            match.Status = MatchStatus.Cancelled;
            occurrence.Status = MatchOccurrenceStatus.Cancelled;

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return CancelMatchResult.Cancelled(match, occurrence);
    }
}
