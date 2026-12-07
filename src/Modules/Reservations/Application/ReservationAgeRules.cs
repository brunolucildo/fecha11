namespace Fecha11.Modules.Reservations.Application;

/// <summary>Resultado de <see cref="ReservationAgeRules.Evaluate"/>.</summary>
public enum AgeCheckResult
{
    Allowed,
    BirthDateRequired,
    NotAllowed,
}

/// <summary>
/// Faixa etária da partida (spec 0010, R3/P1/P5). A idade é calculada na
/// <b>data da ocorrência</b> no fuso <c>America/Sao_Paulo</c> (não na data da
/// solicitação), pura e sem I/O para ser testada em unidade.
/// </summary>
public static class ReservationAgeRules
{
    private static readonly TimeZoneInfo SaoPauloTimeZone = ResolveSaoPauloTimeZone();

    public static AgeCheckResult Evaluate(DateOnly? birthDate, int? minAge, int? maxAge, DateTimeOffset occurrenceStartsAt)
    {
        // Partida sem limite não exige data de nascimento (P1).
        if (minAge is null && maxAge is null)
        {
            return AgeCheckResult.Allowed;
        }

        if (birthDate is null)
        {
            return AgeCheckResult.BirthDateRequired;
        }

        var occurrenceDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(occurrenceStartsAt, SaoPauloTimeZone).DateTime);

        var age = occurrenceDate.Year - birthDate.Value.Year;
        if (occurrenceDate < birthDate.Value.AddYears(age))
        {
            age--;
        }

        return (minAge is null || age >= minAge) && (maxAge is null || age <= maxAge)
            ? AgeCheckResult.Allowed
            : AgeCheckResult.NotAllowed;
    }

    private static TimeZoneInfo ResolveSaoPauloTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        }
        catch (TimeZoneNotFoundException)
        {
            // Fallback para o nome do Windows, quando o IANA não está
            // disponível nativamente (ICU ausente) — mesma regra de negócio.
            return TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
        }
    }
}
