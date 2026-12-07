using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Entrada de <see cref="GetMatchPreviewUseCase.ExecuteAsync"/>.</summary>
public sealed record GetMatchPreviewInput(Guid MatchId);

/// <summary>
/// Prévia pública de uma partida (R7, spec 0009) — registro de Application,
/// nunca o DTO de Presentation. Deliberadamente só nome, categoria e data:
/// sem descrição, organizador, nível, preço nem localização, porque o
/// endpoint é anônimo (Open Graph para bots de preview de link).
/// </summary>
public sealed record MatchPreview(string Name, string SportCategoryId, DateTimeOffset StartsAt);

public enum GetMatchPreviewOutcome { Found, NotFound }

/// <summary>Resultado tipado de <see cref="GetMatchPreviewUseCase"/>; <see cref="Preview"/> só é não nulo em <see cref="GetMatchPreviewOutcome.Found"/>.</summary>
public sealed record GetMatchPreviewResult(GetMatchPreviewOutcome Outcome, MatchPreview? Preview = null);

/// <summary>
/// Caso de uso da prévia anônima (R7, spec 0009 — fatia 1b). Partida
/// inexistente <b>e</b> partida cancelada voltam o mesmo
/// <see cref="GetMatchPreviewOutcome.NotFound"/>, sem diferenciar: um
/// endpoint anônimo não deve revelar o estado de uma partida (enumeração).
/// A ocorrência usada é a de menor <c>StartsAt</c>.
/// </summary>
public sealed class GetMatchPreviewUseCase(DbContext dbContext)
{
    public async Task<GetMatchPreviewResult> ExecuteAsync(GetMatchPreviewInput input, CancellationToken cancellationToken)
    {
        var preview = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(match => match.Id == input.MatchId && match.Status != MatchStatus.Cancelled)
            .SelectMany(
                match => dbContext.Set<MatchOccurrence>()
                    .Where(occurrence => occurrence.MatchId == match.Id)
                    .OrderBy(occurrence => occurrence.StartsAt)
                    .ThenBy(occurrence => occurrence.Id)
                    .Take(1),
                (match, occurrence) => new MatchPreview(match.Name, match.SportCategoryId, occurrence.StartsAt))
            .FirstOrDefaultAsync(cancellationToken);

        return preview is null
            ? new GetMatchPreviewResult(GetMatchPreviewOutcome.NotFound)
            : new GetMatchPreviewResult(GetMatchPreviewOutcome.Found, preview);
    }
}
