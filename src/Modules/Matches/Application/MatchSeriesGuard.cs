using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Guarda de série (spec 0013, A1): editar e cancelar partidas com mais de uma
/// ocorrência chegam na spec 0014. O conjunto de ocorrências de um
/// <see cref="Match"/> só muda na criação; se alguma spec passar a adicionar
/// ocorrências a uma partida existente, esta guarda precisa ser revista.
/// </summary>
internal static class MatchSeriesGuard
{
    public static async Task<bool> HasMultipleOccurrencesAsync(
        DbContext dbContext,
        Guid matchId,
        CancellationToken cancellationToken) =>
        (await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.MatchId == matchId)
            .Select(occurrence => occurrence.Id)
            .Take(2)
            .CountAsync(cancellationToken)) > 1;
}
