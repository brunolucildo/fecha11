using Fecha11.Modules.Reservations.Application;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Unitário de <see cref="ReservationAgeRules"/> (spec 0010, R3/P1/P5): idade
/// na data da ocorrência no fuso America/Sao_Paulo, limites inclusivos e os
/// casos sem data de nascimento. Sem I/O.
/// </summary>
public sealed class ReservationAgeRulesTests
{
    // 2026-06-15 15:00Z = 12:00 em São Paulo (UTC-3, sem horário de verão desde 2019).
    private static readonly DateTimeOffset NoonSaoPaulo2026_06_15 = new(2026, 6, 15, 15, 0, 0, TimeSpan.Zero);

    // ---------------------------------------------------------------------
    // Aniversário no dia e na véspera da ocorrência.
    // ---------------------------------------------------------------------

    [Fact]
    public void Birthday_on_occurrence_day_counts_the_new_age()
    {
        // Nasceu em 15/06/2000: em 15/06/2026 faz 26 anos.
        var birth = new DateOnly(2000, 6, 15);

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, 26, null, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 27, null, NoonSaoPaulo2026_06_15));
    }

    [Fact]
    public void Eve_of_birthday_on_occurrence_day_still_counts_the_previous_age()
    {
        // Nasceu em 16/06/2000: em 15/06/2026 ainda faz 25 anos (aniversário é no dia seguinte).
        var birth = new DateOnly(2000, 6, 16);

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, null, 25, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, null, 24, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 26, null, NoonSaoPaulo2026_06_15));
    }

    // ---------------------------------------------------------------------
    // Virada de dia no fuso: a data da ocorrência é a de São Paulo, não a UTC.
    // ---------------------------------------------------------------------

    [Fact]
    public void Early_utc_start_that_is_still_previous_day_in_sao_paulo_uses_sao_paulo_date()
    {
        // 2026-06-16 02:30Z = 2026-06-15 23:30 em São Paulo. Nasceu em 16/06/2000:
        // pela data de SP faz 25 anos; pela data UTC (16/06) faria 26.
        var startsAt = new DateTimeOffset(2026, 6, 16, 2, 30, 0, TimeSpan.Zero);
        var birth = new DateOnly(2000, 6, 16);

        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 26, null, startsAt));
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, null, 25, startsAt));
    }

    [Fact]
    public void Utc_start_on_next_day_in_sao_paulo_terms_does_not_advance_the_age_early()
    {
        // 2026-06-15 02:30Z = 2026-06-14 23:30 em São Paulo. Nasceu em 15/06/2000:
        // pela data de SP ainda faz 25 anos (faria 26 pela data UTC).
        var startsAt = new DateTimeOffset(2026, 6, 15, 2, 30, 0, TimeSpan.Zero);
        var birth = new DateOnly(2000, 6, 15);

        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 26, null, startsAt));
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, null, 25, startsAt));
    }

    // ---------------------------------------------------------------------
    // Nascido em 29/02 em ano não bissexto. Convenção ATUAL do código:
    // birthDate.AddYears(n) cai em 28/02 (clamp do .NET), então o aniversário
    // é comemorado em 28/02 nos anos não bissextos. Fixado aqui para que uma
    // mudança de convenção seja deliberada (ver nota no ADR/relatório: a
    // regra legal de prazos em anos bissextos é discutível e não foi decidida).
    // ---------------------------------------------------------------------

    [Fact]
    public void Born_on_feb_29_is_one_year_older_on_feb_28_of_a_non_leap_year_under_current_convention()
    {
        // 2026 não é bissexto. 2000-02-29 + 26 anos = 2026-02-28 (clamp).
        var birth = new DateOnly(2000, 2, 29);
        var feb28 = new DateTimeOffset(2026, 2, 28, 15, 0, 0, TimeSpan.Zero); // 12:00 em São Paulo

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, 26, 26, feb28));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 27, null, feb28));
    }

    [Fact]
    public void Born_on_feb_29_is_still_the_previous_age_on_feb_27_of_a_non_leap_year()
    {
        var birth = new DateOnly(2000, 2, 29);
        var feb27 = new DateTimeOffset(2026, 2, 27, 15, 0, 0, TimeSpan.Zero); // 12:00 em São Paulo

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, null, 25, feb27));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 26, null, feb27));
    }

    [Fact]
    public void Born_on_feb_29_keeps_the_new_age_on_mar_1_of_a_non_leap_year()
    {
        var birth = new DateOnly(2000, 2, 29);
        var mar1 = new DateTimeOffset(2026, 3, 1, 15, 0, 0, TimeSpan.Zero); // 12:00 em São Paulo

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, 26, 26, mar1));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, null, 25, mar1));
    }

    // ---------------------------------------------------------------------
    // Limites inclusivos.
    // ---------------------------------------------------------------------

    [Fact]
    public void Min_and_max_limits_are_inclusive_at_the_exact_age()
    {
        var birth = new DateOnly(2000, 6, 15); // 26 anos na ocorrência

        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(birth, 26, 26, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 27, 40, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(birth, 18, 25, NoonSaoPaulo2026_06_15));
    }

    // ---------------------------------------------------------------------
    // Só um dos limites.
    // ---------------------------------------------------------------------

    [Fact]
    public void Only_min_age_rejects_younger_and_accepts_exact_and_older()
    {
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(new DateOnly(2009, 6, 16), 18, null, NoonSaoPaulo2026_06_15)); // 16 anos
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(new DateOnly(2008, 6, 15), 18, null, NoonSaoPaulo2026_06_15)); // 18 exatos
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(new DateOnly(1950, 1, 1), 18, null, NoonSaoPaulo2026_06_15));
    }

    [Fact]
    public void Only_max_age_rejects_older_and_accepts_exact_and_younger()
    {
        Assert.Equal(AgeCheckResult.NotAllowed, ReservationAgeRules.Evaluate(new DateOnly(1986, 6, 15), null, 39, NoonSaoPaulo2026_06_15)); // 40 anos
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(new DateOnly(1986, 6, 16), null, 39, NoonSaoPaulo2026_06_15)); // 39 exatos
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(new DateOnly(2020, 1, 1), null, 39, NoonSaoPaulo2026_06_15));
    }

    // ---------------------------------------------------------------------
    // Sem limite e sem data de nascimento.
    // ---------------------------------------------------------------------

    [Fact]
    public void No_limits_and_no_birth_date_is_allowed()
    {
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(null, null, null, NoonSaoPaulo2026_06_15));
    }

    [Fact]
    public void No_limits_with_birth_date_is_allowed()
    {
        Assert.Equal(AgeCheckResult.Allowed, ReservationAgeRules.Evaluate(new DateOnly(2000, 6, 15), null, null, NoonSaoPaulo2026_06_15));
    }

    [Fact]
    public void Any_limit_without_birth_date_requires_birth_date()
    {
        Assert.Equal(AgeCheckResult.BirthDateRequired, ReservationAgeRules.Evaluate(null, 18, null, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.BirthDateRequired, ReservationAgeRules.Evaluate(null, null, 40, NoonSaoPaulo2026_06_15));
        Assert.Equal(AgeCheckResult.BirthDateRequired, ReservationAgeRules.Evaluate(null, 18, 40, NoonSaoPaulo2026_06_15));
    }
}
