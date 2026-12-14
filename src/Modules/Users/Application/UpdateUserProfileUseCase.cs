using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>Resultado possível de <see cref="UpdateUserProfileUseCase"/>.</summary>
public enum UpdateUserProfileOutcome
{
    Success,
    ValidationFailed,

    /// <summary>
    /// Não deveria acontecer — todo usuário autenticado (policy
    /// <c>EmailVerified</c>) já tem um <see cref="UserProfile"/> criado no
    /// registro (<c>UserProfileInitializer</c>). Defesa em profundidade.
    /// </summary>
    ProfileNotFound,
}

/// <summary>
/// Erro de validação de um campo específico — mesmo papel de
/// <c>IdentityError</c> em <c>RegisterUserResult</c>/<c>ChangePasswordResult</c>,
/// mas local a este módulo (não referencia <c>Microsoft.AspNetCore.Identity</c>).
/// <see cref="Field"/> usa o nome da propriedade de <see cref="UpdateUserProfileInput"/>
/// (mesma convenção de <c>nameof(request.PasswordConfirmation)</c> em
/// <c>AuthController</c>) — o controller usa como chave do <c>ModelState</c>.
/// </summary>
public sealed record ProfileFieldError(string Field, string Message);

/// <summary>
/// Resultado de <see cref="UpdateUserProfileUseCase.ExecuteAsync"/> — mesmo
/// padrão de <c>RegisterUserResult</c>/<c>ChangePasswordResult</c>.
/// </summary>
public sealed class UpdateUserProfileResult
{
    private UpdateUserProfileResult(
        UpdateUserProfileOutcome outcome,
        ProfileResult? profile,
        IReadOnlyList<ProfileFieldError> errors)
    {
        Outcome = outcome;
        Profile = profile;
        Errors = errors;
    }

    public UpdateUserProfileOutcome Outcome { get; }

    public ProfileResult? Profile { get; }

    public IReadOnlyList<ProfileFieldError> Errors { get; }

    public static UpdateUserProfileResult Success(ProfileResult profile) =>
        new(UpdateUserProfileOutcome.Success, profile, []);

    public static UpdateUserProfileResult ValidationFailed(IEnumerable<ProfileFieldError> errors) =>
        new(UpdateUserProfileOutcome.ValidationFailed, null, errors.ToArray());

    public static UpdateUserProfileResult ProfileNotFound() =>
        new(UpdateUserProfileOutcome.ProfileNotFound, null, []);
}

/// <summary>
/// Request de <c>PUT /api/v1/me/profile</c>. Substituição completa dos campos
/// editáveis (plano, "Contratos de dados") — não inclui <c>FullName</c>
/// (não editável nesta spec) nem a foto (<c>PhotoKey</c>, só os endpoints de
/// foto a alteram; nunca aceita por nenhum request DTO).
/// </summary>
public sealed record UpdateUserProfileInput(
    DateOnly? BirthDate,
    string? Phone,
    string? AddressStreet,
    string? AddressCity,
    string? AddressState,
    string? AddressZipCode);

/// <summary>
/// Caso de uso de <c>PUT /api/v1/me/profile</c> (R2, R3, R5). Valida CEP
/// (8 dígitos após remover não dígitos), telefone (10–11 dígitos), UF (lista
/// fechada das 27) e data de nascimento (não pode estar no futuro, comparada
/// no fuso América/São Paulo, nem anterior a 1900) antes de persistir
/// qualquer coisa — nenhum campo é salvo se algum for inválido. Normaliza
/// CEP/telefone para só dígitos antes de gravar.
/// </summary>
public sealed class UpdateUserProfileUseCase(DbContext dbContext, UserPhotoUrlBuilder photoUrlBuilder)
{
    /// <summary>26 estados + Distrito Federal (`.specs/0005-user-profile-preferences.md`).</summary>
    private static readonly HashSet<string> ValidStateCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB",
        "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    };

    /// <summary>
    /// Fuso usado para validar <c>BirthDate</c> (não UTC — plano, "Contratos
    /// de dados"). Resolvido com um nome alternativo no Windows (IANA não é
    /// reconhecido nativamente em algumas imagens), sem mudar a regra.
    /// </summary>
    private static readonly TimeZoneInfo SaoPauloTimeZone = ResolveSaoPauloTimeZone();

    public async Task<UpdateUserProfileResult> ExecuteAsync(
        Guid userId,
        UpdateUserProfileInput input,
        CancellationToken cancellationToken)
    {
        var errors = new List<ProfileFieldError>();

        var normalizedPhone = ValidateAndNormalizePhone(input.Phone, errors);
        var normalizedZipCode = ValidateAndNormalizeZipCode(input.AddressZipCode, errors);
        var normalizedState = ValidateAndNormalizeState(input.AddressState, errors);
        ValidateBirthDate(input.BirthDate, errors);

        if (errors.Count > 0)
        {
            return UpdateUserProfileResult.ValidationFailed(errors);
        }

        var profile = await dbContext.Set<UserProfile>()
            .FirstOrDefaultAsync(p => p.Id == userId, cancellationToken);

        if (profile is null)
        {
            return UpdateUserProfileResult.ProfileNotFound();
        }

        profile.BirthDate = input.BirthDate;
        profile.Phone = normalizedPhone;
        profile.AddressStreet = NormalizeFreeText(input.AddressStreet);
        profile.AddressCity = NormalizeFreeText(input.AddressCity);
        profile.AddressState = normalizedState;
        profile.AddressZipCode = normalizedZipCode;
        // PhotoKey nunca é tocada aqui — só os endpoints de foto a alteram (spec 0034).

        await dbContext.SaveChangesAsync(cancellationToken);

        return UpdateUserProfileResult.Success(GetUserProfileUseCase.ToResult(profile, photoUrlBuilder));
    }

    private static string? ValidateAndNormalizePhone(string? phone, List<ProfileFieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var digits = KeepDigits(phone);
        if (digits.Length is < 10 or > 11)
        {
            errors.Add(new ProfileFieldError(
                nameof(UpdateUserProfileInput.Phone),
                "Telefone inválido. Informe DDD + número (10 ou 11 dígitos)."));
            return null;
        }

        return digits;
    }

    private static string? ValidateAndNormalizeZipCode(string? zipCode, List<ProfileFieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(zipCode))
        {
            return null;
        }

        var digits = KeepDigits(zipCode);
        if (digits.Length != 8)
        {
            errors.Add(new ProfileFieldError(
                nameof(UpdateUserProfileInput.AddressZipCode),
                "CEP inválido. Informe 8 dígitos."));
            return null;
        }

        return digits;
    }

    private static string? ValidateAndNormalizeState(string? state, List<ProfileFieldError> errors)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        var normalized = state.Trim().ToUpperInvariant();
        if (!ValidStateCodes.Contains(normalized))
        {
            errors.Add(new ProfileFieldError(
                nameof(UpdateUserProfileInput.AddressState),
                "UF inválida."));
            return null;
        }

        return normalized;
    }

    private static void ValidateBirthDate(DateOnly? birthDate, List<ProfileFieldError> errors)
    {
        if (birthDate is not { } value)
        {
            return;
        }

        var nowInSaoPaulo = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, SaoPauloTimeZone);
        var today = DateOnly.FromDateTime(nowInSaoPaulo.DateTime);

        if (value > today)
        {
            errors.Add(new ProfileFieldError(
                nameof(UpdateUserProfileInput.BirthDate),
                "Data de nascimento não pode estar no futuro."));
        }
        else if (value.Year < 1900)
        {
            errors.Add(new ProfileFieldError(
                nameof(UpdateUserProfileInput.BirthDate),
                "Data de nascimento inválida."));
        }
    }

    private static string? NormalizeFreeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string KeepDigits(string value) =>
        new([.. value.Where(char.IsDigit)]);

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
