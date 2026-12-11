using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Guarda de escopo (specs 0013/0014): editar ou cancelar a partida inteira só
/// vale com uma ocorrência; com mais de uma, o chamador escolhe uma data ou a
/// série (<c>series-scope-required</c>). O conjunto de ocorrências de um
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
