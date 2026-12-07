using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>Resultado possível de <see cref="UpdateUserPreferencesUseCase"/>.</summary>
public enum UpdateUserPreferencesOutcome
{
    Success,
    ValidationFailed,
}

/// <summary>
/// Erro de validação de um campo específico — mesmo papel de
/// <see cref="ProfileFieldError"/>, mas para o request de preferências.
/// </summary>
public sealed record PreferencesFieldError(string Field, string Message);

/// <summary>
/// Resultado de <see cref="UpdateUserPreferencesUseCase.ExecuteAsync"/> —
/// mesmo padrão de <see cref="UpdateUserProfileResult"/>.
/// </summary>
public sealed class UpdateUserPreferencesResult
{
    private UpdateUserPreferencesResult(
        UpdateUserPreferencesOutcome outcome,
        PreferencesResult? preferences,
        IReadOnlyList<PreferencesFieldError> errors)
    {
        Outcome = outcome;
        Preferences = preferences;
        Errors = errors;
    }

    public UpdateUserPreferencesOutcome Outcome { get; }

    public PreferencesResult? Preferences { get; }

    public IReadOnlyList<PreferencesFieldError> Errors { get; }

    public static UpdateUserPreferencesResult Success(PreferencesResult preferences) =>
        new(UpdateUserPreferencesOutcome.Success, preferences, []);

    public static UpdateUserPreferencesResult ValidationFailed(IEnumerable<PreferencesFieldError> errors) =>
        new(UpdateUserPreferencesOutcome.ValidationFailed, null, errors.ToArray());
}

/// <summary>
/// Request de <c>PUT /api/v1/me/preferences</c>. Substituição completa do
/// conjunto de preferências (mesma semântica de
/// <see cref="UpdateUserProfileInput"/>) — listas de enum chegam como
/// <c>List&lt;string&gt;</c> (contrato JSON usa nomes do enum, não inteiros —
/// plano, "Armazenamento dos campos de lista").
/// </summary>
public sealed record UpdateUserPreferencesInput(
    List<string>? PreferredSportCategories,
    List<string>? PreferredCompetitionLevels,
    int? MinPreferredAge,
    int? MaxPreferredAge,
    int? MaxDistanceKm,
    List<string>? AvailableWeekdays,
    List<string>? PreferredTimesOfDay);

/// <summary>
/// Caso de uso de <c>PUT /api/v1/me/preferences</c> (R4, R5). Valida
/// <c>MinPreferredAge</c>/<c>MaxPreferredAge</c> (0–120 se presentes,
/// <c>Min &lt;= Max</c> se ambos presentes), <c>MaxDistanceKm</c> (1–500 se
/// presente) e cada string de lista contra <see cref="Enum.IsDefined"/> do
/// enum correspondente — rejeita com erro de campo se algum valor for
/// inválido, remove duplicatas silenciosamente antes de salvar. Faz
/// <strong>upsert</strong>: cria a linha de <see cref="UserPreference"/> na
/// primeira escrita se ainda não existir; atualiza em vigor caso já exista.
/// Nenhum campo é persistido se algum for inválido.
/// </summary>
public sealed class UpdateUserPreferencesUseCase(DbContext dbContext)
{
    public async Task<UpdateUserPreferencesResult> ExecuteAsync(
        Guid userId,
        UpdateUserPreferencesInput input,
        CancellationToken cancellationToken)
    {
        var errors = new List<PreferencesFieldError>();

        var sportCategories = ValidateAndParseEnumList<SportCategory>(
            input.PreferredSportCategories,
            nameof(UpdateUserPreferencesInput.PreferredSportCategories),
            errors);

        var competitionLevels = ValidateAndParseEnumList<CompetitionLevel>(
            input.PreferredCompetitionLevels,
            nameof(UpdateUserPreferencesInput.PreferredCompetitionLevels),
            errors);

        var weekdays = ValidateAndParseEnumList<DayOfWeek>(
            input.AvailableWeekdays,
            nameof(UpdateUserPreferencesInput.AvailableWeekdays),
            errors);

        var timesOfDay = ValidateAndParseEnumList<TimeOfDay>(
            input.PreferredTimesOfDay,
            nameof(UpdateUserPreferencesInput.PreferredTimesOfDay),
            errors);

        ValidateAgeRange(input.MinPreferredAge, input.MaxPreferredAge, errors);
        ValidateDistance(input.MaxDistanceKm, errors);

        if (errors.Count > 0)
        {
            return UpdateUserPreferencesResult.ValidationFailed(errors);
        }

        var preference = await dbContext.Set<UserPreference>()
            .FirstOrDefaultAsync(p => p.Id == userId, cancellationToken);

        if (preference is null)
        {
            preference = new UserPreference { Id = userId };
            dbContext.Set<UserPreference>().Add(preference);
        }

        preference.PreferredSportCategories = sportCategories;
        preference.PreferredCompetitionLevels = competitionLevels;
        preference.MinPreferredAge = input.MinPreferredAge;
        preference.MaxPreferredAge = input.MaxPreferredAge;
        preference.MaxDistanceKm = input.MaxDistanceKm;
        preference.AvailableWeekdays = weekdays;
        preference.PreferredTimesOfDay = timesOfDay;

        await dbContext.SaveChangesAsync(cancellationToken);

        return UpdateUserPreferencesResult.Success(GetUserPreferencesUseCase.ToResult(preference));
    }

    /// <summary>
    /// Converte e valida uma lista de strings de enum: cada valor precisa
    /// existir em <typeparamref name="TEnum"/> (<see cref="Enum.IsDefined"/>,
    /// comparação sensível a maiúsculas/minúsculas — mesma forma que
    /// <see cref="object.ToString"/> produz, usada na serialização de
    /// resposta); duplicatas são removidas silenciosamente, preservando a
    /// primeira ocorrência.
    /// </summary>
    private static List<TEnum> ValidateAndParseEnumList<TEnum>(
        List<string>? values,
        string field,
        List<PreferencesFieldError> errors)
        where TEnum : struct, Enum
    {
        if (values is null || values.Count == 0)
        {
            return [];
        }

        var result = new List<TEnum>();
        var seen = new HashSet<TEnum>();

        foreach (var value in values)
        {
            // `Enum.TryParse` sozinho aceita string numérica (ex.: "3") que
            // corresponda ao valor subjacente de um membro definido —
            // exatamente a ambiguidade que o contrato JSON de string quer
            // evitar (plano, "Armazenamento dos campos de lista", nota sobre
            // `DayOfWeek`). O `ToString()` do valor interpretado precisa bater
            // exatamente com o texto recebido (comparação ordinal) para só
            // aceitar o nome do enum, nunca o número.
            if (!Enum.TryParse<TEnum>(value, ignoreCase: false, out var parsed)
                || !Enum.IsDefined(parsed)
                || !string.Equals(parsed.ToString(), value, StringComparison.Ordinal))
            {
                errors.Add(new PreferencesFieldError(
                    field,
                    $"Valor inválido: \"{value}\"."));
                continue;
            }

            if (seen.Add(parsed))
            {
                result.Add(parsed);
            }
        }

        return result;
    }

    private static void ValidateAgeRange(int? minAge, int? maxAge, List<PreferencesFieldError> errors)
    {
        if (minAge is { } min && (min < 0 || min > 120))
        {
            errors.Add(new PreferencesFieldError(
                nameof(UpdateUserPreferencesInput.MinPreferredAge),
                "Idade mínima deve estar entre 0 e 120."));
        }

        if (maxAge is { } max && (max < 0 || max > 120))
        {
            errors.Add(new PreferencesFieldError(
                nameof(UpdateUserPreferencesInput.MaxPreferredAge),
                "Idade máxima deve estar entre 0 e 120."));
        }

        if (minAge is { } minValue && maxAge is { } maxValue && minValue > maxValue)
        {
            errors.Add(new PreferencesFieldError(
                nameof(UpdateUserPreferencesInput.MaxPreferredAge),
                "Idade máxima deve ser maior ou igual à idade mínima."));
        }
    }

    private static void ValidateDistance(int? maxDistanceKm, List<PreferencesFieldError> errors)
    {
        if (maxDistanceKm is { } distance && (distance < 1 || distance > 500))
        {
            errors.Add(new PreferencesFieldError(
                nameof(UpdateUserPreferencesInput.MaxDistanceKm),
                "Distância máxima deve estar entre 1 e 500 km."));
        }
    }
}
