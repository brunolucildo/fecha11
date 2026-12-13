using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Implementação de <see cref="IOccurrenceInfoProvider"/> (spec 0010). Lê a
/// ocorrência e a partida sem rastreamento; usado também pelo
/// <see cref="OccurrenceSeatGate"/> para ler os dados logo depois de travar a
/// linha, então cada chamada vai ao banco (nenhum cache).
/// </summary>
public sealed class OccurrenceInfoProvider(DbContext dbContext, TimeProvider timeProvider) : IOccurrenceInfoProvider
{
    public async Task<NextOpenOccurrence?> GetNextOpenAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var organizerId = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(match => match.Id == matchId)
            .Select(match => (Guid?)match.OrganizerId)
            .FirstOrDefaultAsync(cancellationToken);

        if (organizerId is not { } organizer)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var occurrenceId = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.MatchId == matchId
                && occurrence.Status == MatchOccurrenceStatus.Active
                && occurrence.StartsAt > now)
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.Status == MatchStatus.Active),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, _) => new { occurrence.Id, occurrence.StartsAt })
            .OrderBy(row => row.StartsAt)
            .ThenBy(row => row.Id)
            .Select(row => (Guid?)row.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var info = occurrenceId is { } id ? await GetAsync(matchId, id, cancellationToken) : null;
        return new NextOpenOccurrence(organizer, info);
    }

    public async Task<OccurrenceInfo?> GetAsync(Guid matchId, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.Id == occurrenceId && occurrence.MatchId == matchId)
            .Join(
                dbContext.Set<Match>().AsNoTracking(),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new
                {
                    match.OrganizerId,
                    match.ApprovalMode,
                    match.MinAge,
                    match.MaxAge,
                    match.IsFree,
                    match.PricePerParticipant,
                    MatchStatus = match.Status,
                    OccurrenceStatus = occurrence.Status,
                    occurrence.StartsAt,
                    occurrence.TotalCapacity,
                    occurrence.ConfirmedCount,
                    occurrence.ExternalConfirmedCount,
                })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var isOpen = row.MatchStatus == MatchStatus.Active
            && row.OccurrenceStatus == MatchOccurrenceStatus.Active
            && row.StartsAt > timeProvider.GetUtcNow();

        return new OccurrenceInfo(
            matchId,
            occurrenceId,
            row.OrganizerId,
            row.ApprovalMode == MatchApprovalMode.Automatic,
            row.MinAge,
            row.MaxAge,
            row.StartsAt,
            isOpen,
            row.TotalCapacity,
            row.ConfirmedCount,
            row.ExternalConfirmedCount,
            row.IsFree,
            row.PricePerParticipant,
            row.MatchStatus != MatchStatus.Active || row.OccurrenceStatus != MatchOccurrenceStatus.Active);
    }
}
