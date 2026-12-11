using Fecha11.Modules.Matches.Domain;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Janela de uma ocorrência gerada, já em UTC.</summary>
internal readonly record struct OccurrenceWindow(DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>
/// Cálculo puro (sem I/O) das datas de uma série recorrente (spec 0013). As
/// somas acontecem em horário local America/Sao_Paulo (offset fixo -03:00,
/// sem horário de verão — <c>DATA.md</c>) e o resultado volta em UTC. Cada
/// ocorrência é calculada a partir do início original (<c>k</c> passos), nunca
/// da anterior, então o mensal não deriva (31/01, 28/02, 31/03).
/// </summary>
internal static class RecurrenceSchedule
{
    /// <summary>Máximo de ocorrências aceito por série (R6).</summary>
    public const int MaxOccurrences = 52;

    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(-3);

    /// <summary>
    /// Gera no máximo <see cref="MaxOccurrences"/> + 1 janelas: a janela extra
    /// permite ao chamador detectar que a série excederia o limite sem gerar
    /// uma lista arbitrariamente grande. <paramref name="endDate"/> (data local,
    /// inclusiva) e <paramref name="count"/> (inclui a primeira) são limites
    /// alternativos; <see cref="RecurrenceType.Single"/> devolve só a primeira.
    /// </summary>
    public static IReadOnlyList<OccurrenceWindow> Generate(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        RecurrenceType type,
        DateOnly? endDate,
        int? count)
    {
        var localStart = startsAt.ToOffset(LocalOffset);
        var duration = endsAt - startsAt;
        var maxGenerated = type == RecurrenceType.Single ? 1 : Math.Min(count ?? int.MaxValue, MaxOccurrences + 1);

        var windows = new List<OccurrenceWindow>();

        for (var step = 0; step < maxGenerated; step++)
        {
            var localOccurrenceStart = AddSteps(localStart, type, step);

            if (endDate is { } limit && DateOnly.FromDateTime(localOccurrenceStart.DateTime) > limit)
            {
                break;
            }

            var occurrenceStart = localOccurrenceStart.ToUniversalTime();
            windows.Add(new OccurrenceWindow(occurrenceStart, occurrenceStart + duration));
        }

        return windows;
    }

    /// <summary>
    /// Intervalo mínimo entre ocorrências; a duração da partida precisa ser
    /// menor que isso para as ocorrências não se sobreporem (mensal usa 28 dias,
    /// o mês mais curto).
    /// </summary>
    public static TimeSpan MinimumInterval(RecurrenceType type) => type switch
    {
        RecurrenceType.Daily => TimeSpan.FromDays(1),
        RecurrenceType.Weekly => TimeSpan.FromDays(7),
        RecurrenceType.Biweekly => TimeSpan.FromDays(14),
        RecurrenceType.Monthly => TimeSpan.FromDays(28),
        _ => TimeSpan.MaxValue,
    };

    private static DateTimeOffset AddSteps(DateTimeOffset localStart, RecurrenceType type, int step) => type switch
    {
        RecurrenceType.Daily => localStart.AddDays(step),
        RecurrenceType.Weekly => localStart.AddDays(7 * step),
        RecurrenceType.Biweekly => localStart.AddDays(14 * step),
        RecurrenceType.Monthly => localStart.AddMonths(step),
        _ => localStart,
    };
}
