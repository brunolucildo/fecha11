using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Entrada de <see cref="GetMatchPreviewUseCase.ExecuteAsync"/>.</summary>
public sealed record GetMatchPreviewInput(Guid MatchId, string? OccurrenceId = null);

/// <summary>
/// Prévia pública de uma partida (R7, spec 0009) — registro de Application,
/// nunca o DTO de Presentation. Deliberadamente só nome, categoria e data:
/// sem descrição, organizador, nível, preço nem localização, porque o
/// endpoint é anônimo (Open Graph para bots de preview de link).
/// </summary>
public sealed record MatchPreview(
    string Name,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    MatchCoverImageSource CoverImageSource = MatchCoverImageSource.None,
    string? CoverImageKey = null);

public enum GetMatchPreviewOutcome { Found, NotFound }

/// <summary>Resultado tipado de <see cref="GetMatchPreviewUseCase"/>; <see cref="Preview"/> só é não nulo em <see cref="GetMatchPreviewOutcome.Found"/>.</summary>
public sealed record GetMatchPreviewResult(GetMatchPreviewOutcome Outcome, MatchPreview? Preview = null);

/// <summary>
/// Caso de uso da prévia anônima (R7, spec 0009 — fatia 1b). Partida
/// inexistente <b>e</b> partida cancelada voltam o mesmo
/// <see cref="GetMatchPreviewOutcome.NotFound"/>, sem diferenciar: um
/// endpoint anônimo não deve revelar o estado de uma partida (enumeração).
/// A ocorrência usada segue <see cref="OccurrenceSelection"/> (spec 0013); <c>OccurrenceId</c> inválido, de outra partida ou de ocorrência cancelada (spec 0014) também é <see cref="GetMatchPreviewOutcome.NotFound"/>. Sem lista nem contagens de ocorrências.
/// </summary>
public sealed class GetMatchPreviewUseCase(DbContext dbContext, TimeProvider timeProvider)
{
    public async Task<GetMatchPreviewResult> ExecuteAsync(GetMatchPreviewInput input, CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.Id == input.MatchId && m.Status != MatchStatus.Cancelled)
            .Select(m => new { m.Name, m.SportCategoryId, m.CoverImageSource, m.CoverImageKey })
            .FirstOrDefaultAsync(cancellationToken);

        if (match is null)
        {
            return new GetMatchPreviewResult(GetMatchPreviewOutcome.NotFound);
        }

        var occurrences = await OccurrenceSelection.LoadOrderedAsync(dbContext, input.MatchId, cancellationToken);
        var occurrence = OccurrenceSelection.Choose(occurrences, input.OccurrenceId, timeProvider.GetUtcNow());

        return occurrence is null || occurrence.Status == MatchOccurrenceStatus.Cancelled
            ? new GetMatchPreviewResult(GetMatchPreviewOutcome.NotFound)
            : new GetMatchPreviewResult(
                GetMatchPreviewOutcome.Found,
                new MatchPreview(match.Name, match.SportCategoryId, occurrence.StartsAt, match.CoverImageSource, match.CoverImageKey));
    }
}
