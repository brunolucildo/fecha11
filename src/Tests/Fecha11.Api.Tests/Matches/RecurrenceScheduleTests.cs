using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Xunit;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Testes unitários (sem banco) da função pura de geração de datas da série
/// (spec 0013, plano "Geração"). <c>RecurrenceSchedule</c> é <c>internal</c>;
/// o módulo Matches expõe <c>InternalsVisibleTo</c> para
/// <c>Fecha11.Api.Tests</c>, então os testes chamam o código diretamente.
/// </summary>
public sealed class RecurrenceScheduleTests
{
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(-3);

    // ---------------------------------------------------------------------
    // Contagem por tipo (cada tipo, limite por quantidade).
    // ---------------------------------------------------------------------

    [Fact]
    public void Daily_by_count_steps_one_day_each()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Daily, count: 4);

        Assert.Equal(
            new[] { new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 4) },
            LocalDates(windows));
    }

    [Fact]
    public void Weekly_by_count_steps_seven_days_each()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Weekly, count: 3);

        Assert.Equal(
            new[] { new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 15) },
            LocalDates(windows));
    }

    [Fact]
    public void Biweekly_by_count_steps_fourteen_days_each()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Biweekly, count: 3);

        Assert.Equal(
            new[] { new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 29) },
            LocalDates(windows));
    }

    [Fact]
    public void Monthly_by_count_keeps_the_same_day_of_month()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Monthly, count: 3);

        Assert.Equal(
            new[] { new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 1) },
            LocalDates(windows));
    }

    [Fact]
    public void Single_returns_only_the_first_window_regardless_of_limits()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Single, count: 5);

        Assert.Single(windows);
        Assert.Equal(start.ToUniversalTime(), windows[0].StartsAt);
    }

    // ---------------------------------------------------------------------
    // Limite por data final (inclusivo, data local).
    // ---------------------------------------------------------------------

    [Fact]
    public void Daily_by_end_date_includes_the_end_date_itself()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Daily, endDate: new DateOnly(2026, 12, 3));

        Assert.Equal(3, windows.Count);
        Assert.Equal(new DateOnly(2026, 12, 3), LocalDates(windows)[^1]);
    }

    [Fact]
    public void Weekly_by_end_date_is_inclusive_when_end_date_is_the_kth_local_date()
    {
        var start = LocalStart(2026, 12, 1, 20);

        var inclusive = Generate(start, start.AddHours(2), RecurrenceType.Weekly, endDate: new DateOnly(2026, 12, 15));
        var justBefore = Generate(start, start.AddHours(2), RecurrenceType.Weekly, endDate: new DateOnly(2026, 12, 14));

        Assert.Equal(3, inclusive.Count);
        Assert.Equal(2, justBefore.Count);
    }

    [Fact]
    public void Biweekly_by_end_date_is_inclusive_when_end_date_is_the_kth_local_date()
    {
        var start = LocalStart(2026, 12, 1, 20);

        var inclusive = Generate(start, start.AddHours(2), RecurrenceType.Biweekly, endDate: new DateOnly(2026, 12, 15));
        var justBefore = Generate(start, start.AddHours(2), RecurrenceType.Biweekly, endDate: new DateOnly(2026, 12, 14));

        Assert.Equal(2, inclusive.Count);
        Assert.Single(justBefore);
    }

    [Fact]
    public void Monthly_by_end_date_is_inclusive_on_the_same_day_of_month()
    {
        var start = LocalStart(2026, 12, 1, 20);

        var inclusive = Generate(start, start.AddHours(2), RecurrenceType.Monthly, endDate: new DateOnly(2027, 1, 1));
        var justBefore = Generate(start, start.AddHours(2), RecurrenceType.Monthly, endDate: new DateOnly(2026, 12, 31));

        Assert.Equal(2, inclusive.Count);
        Assert.Equal(new DateOnly(2027, 1, 1), LocalDates(inclusive)[^1]);
        Assert.Single(justBefore);
    }

    [Fact]
    public void End_date_equal_to_first_local_date_yields_a_single_window()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Daily, endDate: new DateOnly(2026, 12, 1));

        Assert.Single(windows);
    }

    // ---------------------------------------------------------------------
    // Fuso: a data local (America/Sao_Paulo, -03:00) é a que conta, não a UTC.
    // ---------------------------------------------------------------------

    [Fact]
    public void Utc_input_near_midnight_counts_the_local_date_for_the_end_date()
    {
        // 2026-12-11T01:00Z é 2026-12-10 22:00 em -03:00: dia 10 local.
        var start = new DateTimeOffset(2026, 12, 11, 1, 0, 0, TimeSpan.Zero);

        var threeDays = Generate(start, start.AddHours(2), RecurrenceType.Daily, endDate: new DateOnly(2026, 12, 12));
        var twoDays = Generate(start, start.AddHours(2), RecurrenceType.Daily, endDate: new DateOnly(2026, 12, 11));

        Assert.Equal(new[] { new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 12) }, LocalDates(threeDays));
        Assert.Equal(2, twoDays.Count);
        // Terceira ocorrência = início + 2 dias em UTC (2026-12-13T01:00Z = 12/12 22:00 local).
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 1, 0, 0, TimeSpan.Zero), threeDays[2].StartsAt);
    }

    // ---------------------------------------------------------------------
    // Mensal sem deriva a partir de 31/01 (não bissexto e bissexto).
    // ---------------------------------------------------------------------

    [Fact]
    public void Monthly_from_jan_31_in_a_non_leap_year_clamps_to_month_end_without_drift()
    {
        var start = LocalStart(2027, 1, 31, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Monthly, count: 4);

        Assert.Equal(
            new[] { new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31), new DateOnly(2027, 4, 30) },
            LocalDates(windows));
    }

    [Fact]
    public void Monthly_from_jan_31_in_a_leap_year_uses_feb_29_and_returns_to_day_31()
    {
        var start = LocalStart(2028, 1, 31, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Monthly, count: 3);

        Assert.Equal(
            new[] { new DateOnly(2028, 1, 31), new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 31) },
            LocalDates(windows));
    }

    [Fact]
    public void Monthly_by_end_date_from_jan_31_does_not_drift_to_the_28th()
    {
        var start = LocalStart(2027, 1, 31, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Monthly, endDate: new DateOnly(2027, 3, 31));

        Assert.Equal(
            new[] { new DateOnly(2027, 1, 31), new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31) },
            LocalDates(windows));
    }

    // ---------------------------------------------------------------------
    // Duração, UTC, ordenação e teto de 53 janelas.
    // ---------------------------------------------------------------------

    [Fact]
    public void Each_window_ends_at_its_start_plus_the_template_duration()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var duration = TimeSpan.FromHours(2) + TimeSpan.FromMinutes(30);

        var windows = Generate(start, start + duration, RecurrenceType.Weekly, count: 3);

        Assert.All(windows, window => Assert.Equal(duration, window.EndsAt - window.StartsAt));
    }

    [Fact]
    public void Windows_are_in_utc_and_strictly_ordered_by_start()
    {
        var start = LocalStart(2026, 12, 1, 20);
        var windows = Generate(start, start.AddHours(2), RecurrenceType.Biweekly, count: 6);

        Assert.All(windows, window =>
        {
            Assert.Equal(TimeSpan.Zero, window.StartsAt.Offset);
            Assert.Equal(TimeSpan.Zero, window.EndsAt.Offset);
        });

        for (var i = 1; i < windows.Count; i++)
        {
            Assert.True(windows[i].StartsAt > windows[i - 1].StartsAt);
        }
    }

    [Fact]
    public void Huge_count_is_capped_at_53_windows_without_throwing()
    {
        var start = LocalStart(2026, 12, 1, 20);

        var daily = Generate(start, start.AddHours(2), RecurrenceType.Daily, count: int.MaxValue);
        var monthly = Generate(start, start.AddHours(2), RecurrenceType.Monthly, count: int.MaxValue);

        Assert.Equal(53, daily.Count);
        Assert.Equal(53, monthly.Count);
    }

    [Fact]
    public void Limit_by_count_of_52_generates_exactly_52()
    {
        var start = LocalStart(2026, 12, 1, 20);

        var windows = Generate(start, start.AddHours(2), RecurrenceType.Weekly, count: 52);

        Assert.Equal(52, windows.Count);
    }

    [Fact]
    public void Minimum_interval_matches_each_step_and_monthly_uses_the_shortest_month()
    {
        Assert.Equal(TimeSpan.FromDays(1), MinimumInterval(RecurrenceType.Daily));
        Assert.Equal(TimeSpan.FromDays(7), MinimumInterval(RecurrenceType.Weekly));
        Assert.Equal(TimeSpan.FromDays(14), MinimumInterval(RecurrenceType.Biweekly));
        Assert.Equal(TimeSpan.FromDays(28), MinimumInterval(RecurrenceType.Monthly));
    }

    // ---------------------------------------------------------------------
    // Helpers (chamam RecurrenceSchedule diretamente).
    // ---------------------------------------------------------------------

    private static DateTimeOffset LocalStart(int year, int month, int day, int hour) =>
        new(new DateTime(year, month, day, hour, 0, 0), LocalOffset);

    private static IReadOnlyList<OccurrenceWindow> Generate(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        RecurrenceType type,
        DateOnly? endDate = null,
        int? count = null) =>
        RecurrenceSchedule.Generate(startsAt, endsAt, type, endDate, count);

    private static TimeSpan MinimumInterval(RecurrenceType type) =>
        RecurrenceSchedule.MinimumInterval(type);

    private static DateOnly[] LocalDates(IReadOnlyList<OccurrenceWindow> windows) =>
        windows.Select(window => DateOnly.FromDateTime(window.StartsAt.ToOffset(LocalOffset).DateTime)).ToArray();
}
