using System.Globalization;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Geography;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Validação pura de negócio dos campos editáveis de uma partida (nome,
/// faixa etária, preço, datas, capacidade, UF/CEP, modo de aprovação) —
/// compartilhada entre <see cref="CreateMatchUseCase"/> e
/// <c>UpdateMatchUseCase</c> (fatia 2), já que "PATCH revalida tudo que POST
/// valida" (plano, "Semântica do PATCH"). Os nomes de campo usados em
/// <see cref="MatchValidationError.Field"/> são string literals (não
/// <c>nameof</c>) de propósito — este helper não é acoplado a um dos dois
/// records de input de cada caso de uso; como ambos usam os mesmos nomes de
/// propriedade (<c>Name</c>, <c>MinAge</c> etc.), o valor é idêntico de
/// qualquer forma.
/// </summary>
internal static class MatchFieldValidation
{
    public static List<MatchValidationError> Validate(
        string name,
        int? minAge,
        int? maxAge,
        bool isFree,
        decimal? pricePerParticipant,
        string approvalMode,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int totalCapacity,
        int minimumPlayers,
        string addressState,
        string addressZipCode,
        TimeProvider timeProvider)
    {
        var errors = new List<MatchValidationError>();

        AddIdentityErrors(errors, name, minAge, maxAge, isFree, pricePerParticipant, approvalMode);
        AddOccurrenceErrors(errors, startsAt, endsAt, totalCapacity, minimumPlayers, timeProvider);
        AddAddressErrors(errors, addressState, addressZipCode);

        return errors;
    }

    /// <summary>
    /// Só os campos compartilhados do <see cref="Match"/> (nome, idades, preço,
    /// aprovação, UF/CEP), para a edição da série (spec 0014), que não recebe
    /// datas completas: as mesmas regras de <see cref="Validate"/>.
    /// </summary>
    public static List<MatchValidationError> ValidateMatchFields(
        string name,
        int? minAge,
        int? maxAge,
        bool isFree,
        decimal? pricePerParticipant,
        string approvalMode,
        string addressState,
        string addressZipCode)
    {
        var errors = new List<MatchValidationError>();

        AddIdentityErrors(errors, name, minAge, maxAge, isFree, pricePerParticipant, approvalMode);
        AddAddressErrors(errors, addressState, addressZipCode);

        return errors;
    }

    /// <summary>
    /// Campos de ocorrência opcionais da edição da série (spec 0014): hora de
    /// início (<c>HH:mm</c>, cultura invariante) e duração vêm juntas ou nenhuma;
    /// capacidade 1..1000; mínimo positivo e, com capacidade informada, não maior
    /// que ela.
    /// </summary>
    public static List<MatchValidationError> ValidateSeriesOccurrenceFields(
        string? startTime,
        int? durationMinutes,
        int? totalCapacity,
        int? minimumPlayers,
        out TimeOnly? parsedStartTime)
    {
        var errors = new List<MatchValidationError>();
        parsedStartTime = null;

        if ((startTime is null) != (durationMinutes is null))
        {
            errors.Add(new MatchValidationError("StartTime", "Hora de início e duração devem ser informadas juntas."));
        }

        if (startTime is not null)
        {
            if (TimeOnly.TryParseExact(startTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            {
                parsedStartTime = time;
            }
            else
            {
                errors.Add(new MatchValidationError("StartTime", "A hora de início deve estar no formato HH:mm."));
            }
        }

        if (durationMinutes is { } duration && (duration < 1 || duration > 1440))
        {
            errors.Add(new MatchValidationError("DurationMinutes", "A duração deve estar entre 1 e 1440 minutos."));
        }

        if (totalCapacity is { } capacity && (capacity <= 0 || capacity > 1000))
        {
            errors.Add(new MatchValidationError("TotalCapacity", "A capacidade total deve ser maior que zero e no máximo 1000."));
        }

        if (minimumPlayers is { } minimum)
        {
            if (minimum <= 0)
            {
                errors.Add(new MatchValidationError("MinimumPlayers", "O mínimo de jogadores deve ser maior que zero."));
            }
            else if (totalCapacity is { } requestedCapacity && minimum > requestedCapacity)
            {
                errors.Add(new MatchValidationError("MinimumPlayers", "O mínimo de jogadores não pode exceder a capacidade total."));
            }
        }

        return errors;
    }

    private static void AddIdentityErrors(
        List<MatchValidationError> errors,
        string name,
        int? minAge,
        int? maxAge,
        bool isFree,
        decimal? pricePerParticipant,
        string approvalMode)
    {
        if (name.Trim().Length < 3)
        {
            errors.Add(new MatchValidationError(
                "Name",
                "O nome da partida deve ter pelo menos 3 caracteres (após remover espaços nas pontas)."));
        }

        if (minAge is { } minAgeValue && (minAgeValue < 0 || minAgeValue > 120))
        {
            errors.Add(new MatchValidationError("MinAge", "A idade mínima deve estar entre 0 e 120."));
        }

        if (maxAge is { } maxAgeValue && (maxAgeValue < 0 || maxAgeValue > 120))
        {
            errors.Add(new MatchValidationError("MaxAge", "A idade máxima deve estar entre 0 e 120."));
        }

        if (minAge is { } minAgeToCompare && maxAge is { } maxAgeToCompare && minAgeToCompare > maxAgeToCompare)
        {
            errors.Add(new MatchValidationError("MaxAge", "A idade máxima não pode ser menor que a idade mínima."));
        }

        if (!isFree)
        {
            if (pricePerParticipant is not { } price || price <= 0)
            {
                errors.Add(new MatchValidationError(
                    "PricePerParticipant",
                    "O preço por participante deve ser maior que zero para uma partida paga."));
            }
            else
            {
                if (price > 100_000m)
                {
                    errors.Add(new MatchValidationError(
                        "PricePerParticipant",
                        "O preço por participante excede o limite permitido."));
                }

                if (decimal.Round(price, 2) != price)
                {
                    errors.Add(new MatchValidationError(
                        "PricePerParticipant",
                        "O preço por participante deve ter no máximo 2 casas decimais."));
                }
            }
        }

        if (!IsValidApprovalMode(approvalMode, out _))
        {
            errors.Add(new MatchValidationError("ApprovalMode", "O modo de aprovação deve ser 'Manual' ou 'Automatic'."));
        }
    }

    private static void AddAddressErrors(List<MatchValidationError> errors, string addressState, string addressZipCode)
    {
        if (!BrazilianStates.All.Contains(addressState))
        {
            errors.Add(new MatchValidationError("AddressState", "UF inválida."));
        }

        if (addressZipCode.Length != 8 || !addressZipCode.All(char.IsAsciiDigit))
        {
            errors.Add(new MatchValidationError("AddressZipCode", "CEP deve conter exatamente 8 dígitos."));
        }
    }

    /// <summary>
    /// Spec 0033 (R5): <c>prefilledSlots</c> opcional, total incluindo o organizador; faixa
    /// <c>1..totalCapacity</c>. Ausente (<c>null</c>) é válido (zero externos). Capacidade fora da
    /// faixa já é reportada em <c>TotalCapacity</c>, então a faixa só é checada com capacidade válida.
    /// </summary>
    public static IEnumerable<MatchValidationError> ValidatePrefilledSlots(int? prefilledSlots, int totalCapacity)
    {
        if (prefilledSlots is not { } slots)
        {
            yield break;
        }

        if (totalCapacity is > 0 and <= 1000 && (slots < 1 || slots > totalCapacity))
        {
            yield return new MatchValidationError(
                "PrefilledSlots",
                "As vagas já preenchidas (incluindo você) devem estar entre 1 e a capacidade total.");
        }
        else if (slots < 1)
        {
            yield return new MatchValidationError("PrefilledSlots", "As vagas já preenchidas (incluindo você) devem ser no mínimo 1.");
        }
    }

    /// <summary>
    /// Campos próprios da ocorrência (datas, capacidade, mínimo) para a edição de
    /// uma data isolada (spec 0014): as mesmas regras de <see cref="Validate"/>
    /// mais a guarda de ano, que evita estouro de data em cálculos posteriores.
    /// <paramref name="prefilledSlots"/> (spec 0033, R7) é opcional; informado, deve estar em
    /// <c>1..totalCapacity</c>.
    /// </summary>
    public static List<MatchValidationError> ValidateOccurrence(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int totalCapacity,
        int minimumPlayers,
        TimeProvider timeProvider,
        int? prefilledSlots = null)
    {
        var errors = new List<MatchValidationError>();

        if (startsAt.UtcDateTime.Year > RecurrenceValidation.MaxSupportedStartYear)
        {
            errors.Add(new MatchValidationError("StartsAt", "A data/hora de início está fora do intervalo suportado."));
            return errors;
        }

        AddOccurrenceErrors(errors, startsAt, endsAt, totalCapacity, minimumPlayers, timeProvider);
        errors.AddRange(ValidatePrefilledSlots(prefilledSlots, totalCapacity));
        return errors;
    }

    private static void AddOccurrenceErrors(
        List<MatchValidationError> errors,
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        int totalCapacity,
        int minimumPlayers,
        TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        if (startsAt <= now)
        {
            errors.Add(new MatchValidationError("StartsAt", "A data/hora de início deve ser futura."));
        }

        if (endsAt <= startsAt)
        {
            errors.Add(new MatchValidationError("EndsAt", "A data/hora de término deve ser depois da data/hora de início."));
        }

        if (totalCapacity <= 0 || totalCapacity > 1000)
        {
            errors.Add(new MatchValidationError("TotalCapacity", "A capacidade total deve ser maior que zero e no máximo 1000."));
        }

        if (minimumPlayers <= 0)
        {
            errors.Add(new MatchValidationError("MinimumPlayers", "O mínimo de jogadores deve ser maior que zero."));
        }
        else if (minimumPlayers > totalCapacity)
        {
            errors.Add(new MatchValidationError("MinimumPlayers", "O mínimo de jogadores não pode exceder a capacidade total."));
        }
    }

    /// <summary>
    /// R6: sem default silencioso — <c>Enum.TryParse</c> sozinho aceitaria uma
    /// string puramente numérica (ex. "0") como <c>Manual</c>; o
    /// <c>IsDefined</c> + <c>int.TryParse</c> abaixo rejeita esse caso. Usado
    /// tanto por <see cref="Validate"/> quanto pelos casos de uso, depois de
    /// validado, para o <c>Enum.Parse</c> final.
    /// </summary>
    public static bool IsValidApprovalMode(string value, out MatchApprovalMode mode) =>
        Enum.TryParse(value, ignoreCase: true, out mode)
        && Enum.IsDefined(mode)
        && !int.TryParse(value, out _);
}

/// <summary>
/// Existência de <see cref="SportCategory"/>/<see cref="CompetitionLevel"/>
/// (dado de referência seedado, R1) — mesma consulta usada por
/// <see cref="CreateMatchUseCase"/> e <c>UpdateMatchUseCase</c> (fatia 2),
/// extraída para não duplicar o <c>AnyAsync</c> em dois lugares.
/// </summary>
internal static class MatchReferenceDataValidation
{
    public static Task<bool> SportCategoryExistsAsync(DbContext dbContext, string sportCategoryId, CancellationToken cancellationToken) =>
        dbContext.Set<SportCategory>().AsNoTracking().AnyAsync(category => category.Id == sportCategoryId, cancellationToken);

    public static Task<bool> CompetitionLevelExistsAsync(DbContext dbContext, string competitionLevelId, CancellationToken cancellationToken) =>
        dbContext.Set<CompetitionLevel>().AsNoTracking().AnyAsync(level => level.Id == competitionLevelId, cancellationToken);
}
