using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Teto mensal de chamadas à Places API (spec 0015) contra Postgres real: nunca passa do limite,
/// conta por tipo, recomeça no mês seguinte (mês de cobrança do Google, fuso do Pacífico) e é
/// atômico sob concorrência.
/// </summary>
public sealed class PlacesCallBudgetTests
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static string NewKind() => "t" + Guid.NewGuid().ToString("N")[..12];

    private static PlacesCallBudget Create(IServiceScope scope, int limit, TimeProvider time) =>
        new(scope.ServiceProvider.GetRequiredService<DbContext>(), new PlacesCallBudgetOptions(limit), time, NullLogger<PlacesCallBudget>.Instance);

    private static async Task CleanupAsync(MatchTestFactory factory, params string[] kinds)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DbContext>();
        await db.Set<PlacesApiUsage>().Where(u => kinds.Contains(u.Kind)).ExecuteDeleteAsync();
    }

    [Fact]
    public async Task Reservations_stop_at_the_limit_and_each_kind_has_its_own_counter()
    {
        await using var factory = new MatchTestFactory();
        using var _ = factory.CreateClient();
        var kindA = NewKind();
        var kindB = NewKind();
        var time = new FixedTime(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

        try
        {
            using var scope = factory.Services.CreateScope();
            var budget = Create(scope, limit: 3, time);

            Assert.True(await budget.TryReserveAsync(kindA, CancellationToken.None));
            Assert.True(await budget.TryReserveAsync(kindA, CancellationToken.None));
            Assert.True(await budget.TryReserveAsync(kindA, CancellationToken.None));
            Assert.False(await budget.TryReserveAsync(kindA, CancellationToken.None));
            Assert.False(await budget.TryReserveAsync(kindA, CancellationToken.None));

            Assert.True(await budget.TryReserveAsync(kindB, CancellationToken.None));

            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            Assert.Equal(3, await db.Set<PlacesApiUsage>().Where(u => u.Kind == kindA).Select(u => u.Calls).SingleAsync());
        }
        finally
        {
            await CleanupAsync(factory, kindA, kindB);
        }
    }

    [Fact]
    public async Task The_counter_restarts_in_the_next_billing_month_in_pacific_time()
    {
        await using var factory = new MatchTestFactory();
        using var _ = factory.CreateClient();
        var kind = NewKind();
        // 1º de janeiro 03:00 UTC ainda é 31 de dezembro no Pacífico: continua no mês de dezembro.
        var time = new FixedTime(new DateTimeOffset(2027, 1, 1, 3, 0, 0, TimeSpan.Zero));

        try
        {
            using var scope = factory.Services.CreateScope();
            var budget = Create(scope, limit: 1, time);

            Assert.True(await budget.TryReserveAsync(kind, CancellationToken.None));
            Assert.False(await budget.TryReserveAsync(kind, CancellationToken.None));

            time.Now = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero); // 01:00 de 1º de janeiro no Pacífico
            Assert.True(await budget.TryReserveAsync(kind, CancellationToken.None));
            Assert.False(await budget.TryReserveAsync(kind, CancellationToken.None));

            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var periods = await db.Set<PlacesApiUsage>().Where(u => u.Kind == kind).Select(u => u.Period).OrderBy(p => p).ToListAsync();
            Assert.Equal(["2026-12", "2027-01"], periods);
        }
        finally
        {
            await CleanupAsync(factory, kind);
        }
    }

    [Fact]
    public async Task Concurrent_reservations_never_exceed_the_limit()
    {
        await using var factory = new MatchTestFactory();
        using var _ = factory.CreateClient();
        var kind = NewKind();
        var time = new FixedTime(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
            {
                using var scope = factory.Services.CreateScope();
                return await Create(scope, limit: 10, time).TryReserveAsync(kind, CancellationToken.None);
            }));

            Assert.Equal(10, results.Count(granted => granted));
        }
        finally
        {
            await CleanupAsync(factory, kind);
        }
    }

    [Fact]
    public async Task A_zero_limit_never_grants_a_reservation()
    {
        await using var factory = new MatchTestFactory();
        using var _ = factory.CreateClient();
        var kind = NewKind();

        using var scope = factory.Services.CreateScope();
        Assert.False(await Create(scope, limit: 0, TimeProvider.System).TryReserveAsync(kind, CancellationToken.None));
    }
}
