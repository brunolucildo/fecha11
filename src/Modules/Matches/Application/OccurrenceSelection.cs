using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Escolha da ocorrência exibida em detalhes/preview de uma partida com várias
/// ocorrências (spec 0013). Sem <c>occurrenceId</c>: a ocorrência ativa e
/// futura mais próxima; sem nenhuma, a última não cancelada por <c>StartsAt</c> e, se todas
/// estiverem canceladas, a última (partida única, passada ou cancelada continua
/// exibindo a única/última). Com
/// <c>occurrenceId</c> inválido ou de outra partida: nenhuma (o chamador
/// responde "não encontrada", sem vazar existência).
/// </summary>
internal static class OccurrenceSelection
{
    public static async Task<List<MatchOccurrence>> LoadOrderedAsync(
        DbContext dbContext,
        Guid matchId,
        CancellationToken cancellationToken) =>
        await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.MatchId == matchId)
            .OrderBy(occurrence => occurrence.StartsAt)
            .ThenBy(occurrence => occurrence.Id)
            .ToListAsync(cancellationToken);

    public static MatchOccurrence? Choose(
        IReadOnlyList<MatchOccurrence> ordered,
        string? occurrenceId,
        DateTimeOffset now)
    {
        if (ordered.Count == 0)
        {
            return null;
        }

        if (occurrenceId is not null)
        {
            return Guid.TryParse(occurrenceId, out var id)
                ? ordered.FirstOrDefault(occurrence => occurrence.Id == id)
                : null;
        }

        return ordered.FirstOrDefault(occurrence => occurrence.Status == MatchOccurrenceStatus.Active && occurrence.StartsAt > now)
            ?? ordered.LastOrDefault(occurrence => occurrence.Status != MatchOccurrenceStatus.Cancelled)
            ?? ordered[^1];
    }
}
