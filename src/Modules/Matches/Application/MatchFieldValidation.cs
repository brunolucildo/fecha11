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

        if (!BrazilianStates.All.Contains(addressState))
        {
            errors.Add(new MatchValidationError("AddressState", "UF inválida."));
        }

        if (addressZipCode.Length != 8 || !addressZipCode.All(char.IsAsciiDigit))
        {
            errors.Add(new MatchValidationError("AddressZipCode", "CEP deve conter exatamente 8 dígitos."));
        }

        return errors;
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
