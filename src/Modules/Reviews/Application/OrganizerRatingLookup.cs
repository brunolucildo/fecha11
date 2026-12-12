using Fecha11.Modules.Reviews.Domain;
using Fecha11.Shared.Contracts.Reviews;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reviews.Application;

/// <summary>Implementação de <see cref="IOrganizerRatingLookup"/> (spec 0021): <c>GROUP BY "OrganizerId"</c> em uma consulta.</summary>
public sealed class OrganizerRatingLookup(DbContext dbContext) : IOrganizerRatingLookup
{
    public async Task<IReadOnlyDictionary<Guid, OrganizerRating>> GetAsync(
        IReadOnlyCollection<Guid> organizerIds,
        CancellationToken cancellationToken)
    {
        if (organizerIds.Count == 0)
        {
            return new Dictionary<Guid, OrganizerRating>();
        }

        var ids = organizerIds.Distinct().ToList();
        var rows = await dbContext.Set<Review>()
            .AsNoTracking()
            .Where(review => ids.Contains(review.OrganizerId))
            .GroupBy(review => review.OrganizerId)
            .Select(group => new { OrganizerId = group.Key, Sum = group.Sum(review => (int)review.Rating), Count = group.Count() })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            row => row.OrganizerId,
            row => new OrganizerRating(
                Math.Round((decimal)row.Sum / row.Count, 1, MidpointRounding.AwayFromZero),
                row.Count));
    }
}
