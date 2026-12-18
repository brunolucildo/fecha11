using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Subseção de "Minhas Organizadas" (spec 0012).</summary>
public enum MyMatchSection
{
    Active,
    Past,
}

/// <summary>Entrada de <see cref="ListMyMatchesUseCase.ExecuteAsync"/> — <c>OrganizerId</c> sempre do claim do JWT.</summary>
public sealed record ListMyMatchesInput(Guid OrganizerId, MyMatchSection Section, int Page, int PageSize);

/// <summary>Item de "Minhas Organizadas"; só cidade e UF do endereço, nunca organizador nem coordenadas.</summary>
public sealed record MyMatchItem(
    Guid MatchId,
    Guid OccurrenceId,
    string Name,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string City,
    string State,
    string MatchStatus,
    string OccurrenceStatus,
    int TotalCapacity,
    int ConfirmedCount,
    int AvailableSlots,
    int PendingCount,
    string ShareCode,
    string? Neighborhood,
    bool IsSeries);

public sealed record ListMyMatchesResult(
    IReadOnlyList<MyMatchItem> Items,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>
/// "Minhas Organizadas" (spec 0012, R5–R8): ocorrências das partidas do próprio
/// usuário, divididas em <c>Active</c> e <c>Past</c>. Leitura pura; filtra e
/// pagina no SQL e obtém as contagens de pendentes por lote, só para a página
/// e só em <c>Active</c> (em <c>Past</c> vale 0), pelo contrato
/// <see cref="IOccurrencePendingCountLookup"/>.
/// </summary>
public sealed class ListMyMatchesUseCase(
    DbContext dbContext,
    IOccurrencePendingCountLookup pendingCountLookup,
    TimeProvider timeProvider)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Teto de <c>page</c>: evita overflow de <c>(page - 1) * pageSize</c> em <c>int</c>.</summary>
    public const int MaxPage = 10_000;

    public async Task<ListMyMatchesResult> ExecuteAsync(
        ListMyMatchesInput input,
        CancellationToken cancellationToken)
    {
        var page = Math.Clamp(input.Page, 1, MaxPage);
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);
        var now = timeProvider.GetUtcNow();
        var isActive = input.Section == MyMatchSection.Active;

        var query = dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.OrganizerId == input.OrganizerId),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new { occurrence, match })
            .Join(
                dbContext.Set<MatchLocation>().AsNoTracking(),
                pair => pair.match.Id,
                location => location.Id,
                (pair, location) => new
                {
                    pair.occurrence,
                    pair.match,
                    City = location.AddressCity,
                    State = location.AddressState,
                    Neighborhood = location.AddressNeighborhood,
                });

        query = isActive
            ? query.Where(pair => pair.match.Status == MatchStatus.Active
                && pair.occurrence.Status == MatchOccurrenceStatus.Active
                && pair.occurrence.StartsAt > now)
            : query.Where(pair => pair.match.Status == MatchStatus.Cancelled
                || pair.occurrence.Status == MatchOccurrenceStatus.Cancelled
                || pair.occurrence.StartsAt <= now);

        var ordered = isActive
            ? query.OrderBy(pair => pair.occurrence.StartsAt).ThenBy(pair => pair.occurrence.Id)
            : query.OrderByDescending(pair => pair.occurrence.StartsAt).ThenBy(pair => pair.occurrence.Id);

        var window = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .Select(pair => new
            {
                OccurrenceId = pair.occurrence.Id,
                MatchId = pair.match.Id,
                pair.match.Name,
                pair.match.SportCategoryId,
                pair.occurrence.StartsAt,
                pair.City,
                pair.State,
                MatchStatus = pair.match.Status,
                OccurrenceStatus = pair.occurrence.Status,
                pair.occurrence.TotalCapacity,
                pair.occurrence.ConfirmedCount,
                pair.occurrence.ExternalConfirmedCount,
                pair.match.ShareCode,
                pair.Neighborhood,
                IsSeries = dbContext.Set<MatchOccurrence>()
                    .Count(sibling => sibling.MatchId == pair.match.Id) > 1,
            })
            .ToListAsync(cancellationToken);

        var pageRows = window.Take(pageSize).ToList();

        var pendingCounts = isActive
            ? await pendingCountLookup.GetPendingCountsAsync(
                pageRows.Select(row => row.OccurrenceId).ToList(),
                cancellationToken)
            : new Dictionary<Guid, int>();

        var items = pageRows
            .Select(row => new MyMatchItem(
                row.MatchId,
                row.OccurrenceId,
                row.Name,
                row.SportCategoryId,
                row.StartsAt,
                row.City,
                row.State,
                row.MatchStatus.ToString(),
                row.OccurrenceStatus.ToString(),
                row.TotalCapacity,
                row.ConfirmedCount,
                row.TotalCapacity - row.ConfirmedCount - row.ExternalConfirmedCount,
                pendingCounts.GetValueOrDefault(row.OccurrenceId),
                row.ShareCode,
                row.Neighborhood,
                row.IsSeries))
            .ToList();

        return new ListMyMatchesResult(items, page, pageSize, window.Count > pageSize);
    }
}
