using Fecha11.Modules.Matches.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Teto mensal em Postgres: um <c>INSERT ... ON CONFLICT DO UPDATE ... WHERE Calls &lt; limite</c>
/// atômico (vale entre instâncias e reinícios). Sem linha afetada = teto atingido. O mês é o do
/// fuso do Pacífico, que é o ciclo de cobrança do Google Maps Platform.
/// </summary>
public sealed class PlacesCallBudget(
    DbContext dbContext,
    PlacesCallBudgetOptions options,
    TimeProvider timeProvider,
    ILogger<PlacesCallBudget> logger) : IPlacesCallBudget
{
    private static readonly TimeZoneInfo BillingZone = ResolveBillingZone();

    public async Task<bool> TryReserveAsync(string kind, CancellationToken cancellationToken)
    {
        if (options.MonthlyLimitPerKind <= 0)
        {
            return false;
        }

        var local = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), BillingZone);
        var period = local.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var limit = options.MonthlyLimitPerKind;

        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "PlacesApiUsages" ("Period", "Kind", "Calls")
            VALUES ({period}, {kind}, 1)
            ON CONFLICT ("Period", "Kind") DO UPDATE
                SET "Calls" = "PlacesApiUsages"."Calls" + 1
                WHERE "PlacesApiUsages"."Calls" < {limit}
            """,
            cancellationToken);

        if (affected == 0)
        {
            logger.LogWarning("Places API: teto mensal de chamadas {Kind} atingido ({Limit}).", kind, limit);
        }

        return affected > 0;
    }

    private static TimeZoneInfo ResolveBillingZone()
    {
        foreach (var id in new[] { "America/Los_Angeles", "Pacific Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }
}
