using System.Globalization;
using Fecha11.Modules.Matches.Domain;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Validação e geração da recorrência no POST de criação (spec 0013, R1–R7).
/// Só o Create usa: o PATCH não tem campos de recorrência. Roda depois de
/// <see cref="MatchFieldValidation"/> (datas já coerentes e futuras) e antes do
/// geocoding.
/// </summary>
internal static class RecurrenceValidation
{
    // Margem para o deslocamento ao fuso local e os 53 passos nunca estourarem o ano 9999 (vale também para Single).
    internal const int MaxSupportedStartYear = 9990;

    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(-3);

    public static bool TryBuild(
        string? type,
        string? endDateText,
        int? count,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        out IReadOnlyList<OccurrenceWindow> occurrences,
        out List<MatchValidationError> errors)
    {
        errors = [];
        occurrences = [];

        if (!TryParseType(type, out var recurrenceType))
        {
            errors.Add(new MatchValidationError(
                "RecurrenceType",
                "O tipo de recorrência deve ser 'Single', 'Daily', 'Weekly', 'Biweekly' ou 'Monthly'."));
            return false;
        }

        if (startsAt.UtcDateTime.Year > MaxSupportedStartYear)
        {
            errors.Add(new MatchValidationError("StartsAt", "A data/hora de início está fora do intervalo suportado."));
            return false;
        }

        var hasEndDate = !string.IsNullOrWhiteSpace(endDateText);

        if (recurrenceType == RecurrenceType.Single)
        {
            if (hasEndDate)
            {
                errors.Add(new MatchValidationError(
                    "RecurrenceEndDate",
                    "A data final só vale para partidas recorrentes."));
            }

            if (count is not null)
            {
                errors.Add(new MatchValidationError(
                    "RecurrenceCount",
                    "A quantidade de ocorrências só vale para partidas recorrentes."));
            }

            if (errors.Count > 0)
            {
                return false;
            }

            occurrences = RecurrenceSchedule.Generate(startsAt, endsAt, recurrenceType, null, null);
            return true;
        }

        if (hasEndDate == (count is not null))
        {
            errors.Add(new MatchValidationError(
                "RecurrenceEndDate",
                "Informe a data final ou a quantidade de ocorrências (apenas uma das duas)."));
            return false;
        }

        var limitField = hasEndDate ? "RecurrenceEndDate" : "RecurrenceCount";
        DateOnly? endDate = null;

        if (hasEndDate)
        {
            if (!DateOnly.TryParseExact(endDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedEndDate))
            {
                errors.Add(new MatchValidationError(limitField, "A data final deve estar no formato AAAA-MM-DD."));
                return false;
            }

            if (parsedEndDate < DateOnly.FromDateTime(startsAt.ToOffset(LocalOffset).DateTime))
            {
                errors.Add(new MatchValidationError(limitField, "A data final não pode ser anterior à data de início."));
                return false;
            }

            endDate = parsedEndDate;
        }
        else if (count < 1)
        {
            errors.Add(new MatchValidationError(limitField, "A quantidade de ocorrências deve ser maior que zero."));
            return false;
        }

        if (endsAt - startsAt >= RecurrenceSchedule.MinimumInterval(recurrenceType))
        {
            errors.Add(new MatchValidationError(
                "EndsAt",
                "A duração deve ser menor que o intervalo da recorrência."));
            return false;
        }

        occurrences = RecurrenceSchedule.Generate(startsAt, endsAt, recurrenceType, endDate, count);

        if (occurrences.Count > RecurrenceSchedule.MaxOccurrences)
        {
            errors.Add(new MatchValidationError(
                limitField,
                $"Uma série pode ter no máximo {RecurrenceSchedule.MaxOccurrences} ocorrências."));
        }
        else if (occurrences.Count < 2)
        {
            errors.Add(new MatchValidationError(
                limitField,
                "A série precisa ter pelo menos 2 ocorrências; para uma única data, use a recorrência 'Única'."));
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// Ausente vale <see cref="RecurrenceType.Single"/>. Compara contra os nomes
    /// do enum (sem diferenciar caixa): <c>Enum.TryParse</c> aceitaria número e
    /// listas separadas por vírgula, que combinadas por OU binário virariam
    /// outro membro válido.
    /// </summary>
    private static bool TryParseType(string? value, out RecurrenceType type)
    {
        type = RecurrenceType.Single;

        if (value is null)
        {
            return true;
        }

        foreach (var name in Enum.GetNames<RecurrenceType>())
        {
            if (string.Equals(name, value, StringComparison.OrdinalIgnoreCase))
            {
                type = Enum.Parse<RecurrenceType>(name);
                return true;
            }
        }

        return false;
    }
}
