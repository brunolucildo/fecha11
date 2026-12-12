using Fecha11.Modules.Reviews.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reviews.Application;

/// <summary>Avaliação recebida pelo organizador: sem autor (spec 0021, R7).</summary>
public sealed record ReceivedReview(short Rating, string? Comment, DateTimeOffset CreatedAt, string MatchName, DateTimeOffset? OccurrenceStartsAt);

public sealed record ReceivedReviewsPage(
    IReadOnlyList<ReceivedReview> Items,
    int Page,
    int PageSize,
    int TotalCount,
    decimal? Average,
    bool HasNextPage);

/// <summary>
/// Avaliações recebidas pelo usuário autenticado como organizador. Filtra pelo id do token (nunca por parâmetro),
/// pagina no SQL e nunca expõe o autor. O nome da partida vem do contrato <see cref="IOccurrenceSummaryLookup"/> em lote.
/// </summary>
public sealed class ReceivedReviewsUseCase(DbContext dbContext, IOccurrenceSummaryLookup occurrenceSummaryLookup)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    public async Task<ReceivedReviewsPage> ExecuteAsync(Guid organizerId, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var currentPage = page is > 0 ? page.Value : 1;
        var size = pageSize is > 0 ? Math.Min(pageSize.Value, MaxPageSize) : DefaultPageSize;

        var query = dbContext.Set<Review>().AsNoTracking().Where(r => r.OrganizerId == organizerId);
        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new ReceivedReviewsPage([], currentPage, size, 0, null, false);
        }

        var average = await query.AverageAsync(r => (decimal)r.Rating, cancellationToken);
        var rows = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((currentPage - 1) * size)
            .Take(size)
            .Select(r => new { r.Rating, r.Comment, r.CreatedAt, r.OccurrenceId })
            .ToListAsync(cancellationToken);

        var summaries = rows.Count == 0
            ? new Dictionary<Guid, OccurrenceSummary>()
            : (await occurrenceSummaryLookup.GetAsync(rows.Select(r => r.OccurrenceId).Distinct().ToList(), cancellationToken))
                .ToDictionary(x => x.Key, x => x.Value);

        var items = rows
            .Select(r => summaries.TryGetValue(r.OccurrenceId, out var summary)
                ? new ReceivedReview(r.Rating, r.Comment, r.CreatedAt, summary.Name, summary.StartsAt)
                : new ReceivedReview(r.Rating, r.Comment, r.CreatedAt, "Partida", null))
            .ToList();

        return new ReceivedReviewsPage(
            items,
            currentPage,
            size,
            totalCount,
            Math.Round(average, 1, MidpointRounding.AwayFromZero),
            (long)currentPage * size < totalCount);
    }
}
