using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Implementação de <see cref="IOccurrenceSummaryLookup"/> (spec 0012): uma
/// consulta por lote (ocorrência + partida + localização), só leitura. Só
/// projeta cidade e UF do endereço — nunca rua, CEP nem coordenadas.
/// </summary>
public sealed class OccurrenceSummaryLookup(DbContext dbContext) : IOccurrenceSummaryLookup
{
    public async Task<IReadOnlyDictionary<Guid, OccurrenceSummary>> GetAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        CancellationToken cancellationToken)
    {
        if (occurrenceIds.Count == 0)
        {
            return new Dictionary<Guid, OccurrenceSummary>();
        }

        var ids = occurrenceIds.ToList();

        var rows = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => ids.Contains(occurrence.Id))
            .Join(
                dbContext.Set<Match>().AsNoTracking(),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new { occurrence, match })
            .Join(
                dbContext.Set<MatchLocation>().AsNoTracking(),
                pair => pair.match.Id,
                location => location.Id,
                (pair, location) => new
                {
                    OccurrenceId = pair.occurrence.Id,
                    MatchId = pair.match.Id,
                    pair.match.Name,
                    pair.match.SportCategoryId,
                    pair.occurrence.StartsAt,
                    City = location.AddressCity,
                    State = location.AddressState,
                    MatchStatus = pair.match.Status,
                    OccurrenceStatus = pair.occurrence.Status,
                    pair.occurrence.TotalCapacity,
                    pair.occurrence.ConfirmedCount,
                    pair.match.OrganizerId,
                    pair.occurrence.EndsAt,
                    pair.occurrence.ExternalConfirmedCount,
                })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            row => row.OccurrenceId,
            row => new OccurrenceSummary(
                row.MatchId,
                row.Name,
                row.SportCategoryId,
                row.StartsAt,
                row.City,
                row.State,
                row.MatchStatus.ToString(),
                row.OccurrenceStatus.ToString(),
                row.TotalCapacity,
                row.ConfirmedCount,
                row.OrganizerId,
                row.EndsAt,
                row.ExternalConfirmedCount));
    }
}
