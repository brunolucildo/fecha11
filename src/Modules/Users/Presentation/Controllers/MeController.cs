using System.Security.Claims;
using Fecha11.Modules.Users.Application;
using Fecha11.Modules.Users.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Users.Presentation.Controllers;

/// <summary>
/// Endpoints do próprio perfil (módulo Users). Cobre a fatia 1 ("Perfil —
/// dados pessoais") da spec 0005: R1 (ver o próprio perfil), R2 (editar), R3
/// (validação de campo), R5 (isolamento — só o próprio usuário, via claim do
/// JWT), R6 (nome de exibição).
///
/// Controller fino (`.docs/DEVELOPMENT.md`): só valida o request, resolve o
/// <c>userId</c> a partir do claim <see cref="ClaimTypes.NameIdentifier"/> do
/// JWT (nunca injeta <c>UserManager&lt;ApplicationUser&gt;</c> nem referencia
/// o módulo Identity — ADR 0003/0007), chama o caso de uso e traduz o
/// resultado em <c>IActionResult</c>/Problem Details.
///
/// Perfil e preferências não têm rate limit (não são sensíveis a força bruta);
/// só <c>PUT</c>/<c>DELETE</c> da foto usam <c>[EnableRateLimiting(ProfilePhotoUploads)]</c>
/// (spec 0034).
/// </summary>
[ApiController]
[Route("api/v1/me")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MeController(
    GetUserProfileUseCase getUserProfileUseCase,
    UpdateUserProfileUseCase updateUserProfileUseCase,
    GetUserPreferencesUseCase getUserPreferencesUseCase,
    UpdateUserPreferencesUseCase updateUserPreferencesUseCase,
    UploadProfilePhotoUseCase uploadProfilePhotoUseCase,
    RemoveProfilePhotoUseCase removeProfilePhotoUseCase) : ControllerBase
{
    /// <summary>Ver o próprio perfil (R1) — orquestração em <see cref="GetUserProfileUseCase"/>.</summary>
    [HttpGet("profile")]
    [ProducesResponseType(typeof(ProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProfile(CancellationToken cancellationToken)
    {
        var userId = GetUserId();

        var profile = await getUserProfileUseCase.ExecuteAsync(userId, cancellationToken);

        return profile is null ? ProfileNotFoundProblem() : Ok(ProfileResponse.FromResult(profile));
    }

    /// <summary>Editar o próprio perfil (R2, R3, R6) — orquestração em <see cref="UpdateUserProfileUseCase"/>.</summary>
    [HttpPut("profile")]
    [ProducesResponseType(typeof(ProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request, CancellationToken cancellationToken)
    {
        var userId = GetUserId();

        var input = new UpdateUserProfileInput(
            request.BirthDate,
            request.Phone,
            request.AddressStreet,
            request.AddressCity,
            request.AddressState,
            request.AddressZipCode);

        var result = await updateUserProfileUseCase.ExecuteAsync(userId, input, cancellationToken);

        switch (result.Outcome)
        {
            case UpdateUserProfileOutcome.Success:
                return Ok(ProfileResponse.FromResult(result.Profile!));

            case UpdateUserProfileOutcome.ValidationFailed:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Field, error.Message);
                }

                return ValidationProblem(ModelState);

            default:
                return ProfileNotFoundProblem();
        }
    }

    /// <summary>
    /// Enviar/trocar a própria foto (R1, R2, R4, R5; spec 0034) — <c>multipart/form-data</c>
    /// com o campo <c>file</c> (JPEG/PNG/WebP, até 5 MB). Só o próprio usuário (sem id no
    /// contrato). O corpo só é lido depois de confirmar o perfil; a policy da classe já barra
    /// usuário não verificado antes de qualquer leitura. Antiforgery não se aplica (Bearer).
    /// </summary>
    [HttpPut("profile/photo")]
    [EnableRateLimiting(RateLimiterPolicyNames.ProfilePhotoUploads)]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(ProfilePhotoRequestLimits.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ProfilePhotoRequestLimits.MaxRequestBytes)]
    [ProducesResponseType(typeof(ProfilePhotoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> UploadPhoto(CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        var payloadTooLarge = false;

        var result = await uploadProfilePhotoUseCase.ExecuteAsync(
            userId,
            async ct =>
            {
                if (!Request.HasFormContentType)
                {
                    return null;
                }

                try
                {
                    var form = await Request.ReadFormAsync(ct);
                    var file = form.Files.GetFile("file");
                    if (file is null || file.Length == 0)
                    {
                        return null;
                    }

                    if (file.Length > ProfilePhotoRequestLimits.MaxFileBytes)
                    {
                        payloadTooLarge = true;
                        return null;
                    }

                    await using var stream = file.OpenReadStream();
                    using var buffer = new MemoryStream((int)file.Length);
                    await stream.CopyToAsync(buffer, ct);
                    return (ReadOnlyMemory<byte>?)buffer.ToArray();
                }
                catch (Exception ex) when (IsBodyTooLarge(ex))
                {
                    payloadTooLarge = true;
                    return null;
                }
                catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException)
                {
                    // Multipart malformado: sem arquivo utilizável (400 invalid-image).
                    return null;
                }
            },
            cancellationToken);

        return payloadTooLarge ? ImageTooLargeProblem() : PhotoResult(result);
    }

    /// <summary>Remove a própria foto (R5; spec 0034). Idempotente: sem foto também é <c>204</c>.</summary>
    [HttpDelete("profile/photo")]
    [EnableRateLimiting(RateLimiterPolicyNames.ProfilePhotoUploads)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RemovePhoto(CancellationToken cancellationToken)
    {
        var result = await removeProfilePhotoUseCase.ExecuteAsync(GetUserId(), cancellationToken);

        return result.Outcome == ProfilePhotoOutcome.Updated ? NoContent() : PhotoResult(result);
    }

    private static bool IsBodyTooLarge(Exception ex) =>
        ex is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }
        || (ex is InvalidDataException or BadHttpRequestException
            && (ex.Message.Contains("length limit", StringComparison.OrdinalIgnoreCase)
                || ex.InnerException is not null && IsBodyTooLarge(ex.InnerException)));

    private IActionResult PhotoResult(ProfilePhotoResult result) => result.Outcome switch
    {
        ProfilePhotoOutcome.Updated => Ok(new ProfilePhotoResponse(result.PhotoUrl)),
        ProfilePhotoOutcome.ProfileNotFound => ProfileNotFoundProblem(),
        ProfilePhotoOutcome.PhotoConflict => Problem(
            type: "https://fecha11.app/errors/photo-conflict",
            title: "Foto alterada por outra requisição",
            detail: "A foto foi alterada por outra requisição. Tente novamente.",
            statusCode: StatusCodes.Status409Conflict),
        ProfilePhotoOutcome.UnsupportedImageType => Problem(
            type: "https://fecha11.app/errors/unsupported-image-type",
            title: "Formato de imagem não suportado",
            detail: "Use uma imagem JPEG, PNG ou WebP (não animada).",
            statusCode: StatusCodes.Status400BadRequest),
        ProfilePhotoOutcome.ImageTooLarge => ImageTooLargeProblem(),
        ProfilePhotoOutcome.StorageUnavailable => Problem(
            type: "https://fecha11.app/errors/image-storage-unavailable",
            title: "Armazenamento de imagens indisponível",
            detail: "Não foi possível salvar a imagem agora. Tente novamente em instantes.",
            statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Problem(
            type: "https://fecha11.app/errors/invalid-image",
            title: "Imagem inválida",
            detail: "O arquivo não é uma imagem válida (ou está corrompido). Envie uma foto JPEG, PNG ou WebP.",
            statusCode: StatusCodes.Status400BadRequest),
    };

    private ObjectResult ImageTooLargeProblem() => Problem(
        type: "https://fecha11.app/errors/image-too-large",
        title: "Imagem muito grande",
        detail: "A imagem pode ter no máximo 5 MB.",
        statusCode: StatusCodes.Status413PayloadTooLarge);

    /// <summary>
    /// Ver as próprias preferências esportivas (R4) — orquestração em
    /// <see cref="GetUserPreferencesUseCase"/>. Nunca <c>404</c>: se o
    /// usuário ainda não salvou preferências, devolve <c>200</c> com listas
    /// vazias e escalares nulos (plano, "Armazenamento dos campos de lista").
    /// </summary>
    [HttpGet("preferences")]
    [ProducesResponseType(typeof(PreferencesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetPreferences(CancellationToken cancellationToken)
    {
        var userId = GetUserId();

        var preferences = await getUserPreferencesUseCase.ExecuteAsync(userId, cancellationToken);

        return Ok(PreferencesResponse.FromResult(preferences));
    }

    /// <summary>
    /// Editar as próprias preferências esportivas (R4) — orquestração em
    /// <see cref="UpdateUserPreferencesUseCase"/>. Faz upsert (cria a linha
    /// na primeira escrita).
    /// </summary>
    [HttpPut("preferences")]
    [ProducesResponseType(typeof(PreferencesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UpdatePreferences(
        UpdatePreferencesRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();

        var input = new UpdateUserPreferencesInput(
            request.PreferredSportCategories,
            request.PreferredCompetitionLevels,
            request.MinPreferredAge,
            request.MaxPreferredAge,
            request.MaxDistanceKm,
            request.AvailableWeekdays,
            request.PreferredTimesOfDay);

        var result = await updateUserPreferencesUseCase.ExecuteAsync(userId, input, cancellationToken);

        if (result.Outcome == UpdateUserPreferencesOutcome.ValidationFailed)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(error.Field, error.Message);
            }

            return ValidationProblem(ModelState);
        }

        return Ok(PreferencesResponse.FromResult(result.Preferences!));
    }

    /// <summary>
    /// Lê o <c>userId</c> do claim já validado pelo middleware JWT (mesmo
    /// claim que <c>JwtTokenGenerator</c> inclui — <see cref="ClaimTypes.NameIdentifier"/>).
    /// Nunca deveria faltar/ser inválido sob <c>[Authorize]</c> — defesa em
    /// profundidade, não um caminho esperado.
    /// </summary>
    private Guid GetUserId()
    {
        var rawUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.Parse(rawUserId!);
    }

    /// <summary>
    /// 404 "profile-not-found" — não deveria acontecer (todo usuário
    /// autenticado já tem um <c>UserProfile</c> criado no registro), defesa
    /// em profundidade.
    /// </summary>
    private ObjectResult ProfileNotFoundProblem() => Problem(
        type: "https://fecha11.app/errors/profile-not-found",
        title: "Perfil não encontrado",
        detail: "Não foi possível localizar o perfil do usuário autenticado.",
        statusCode: StatusCodes.Status404NotFound);
}

/// <summary>
/// Request de <c>PUT /api/v1/me/profile</c>. Substituição completa dos campos
/// editáveis (plano, "Contratos de dados") — enviar um campo como
/// <c>null</c> explicitamente limpa o valor salvo. Não inclui
/// <c>fullName</c>/<c>photoUrl</c>/<c>email</c> (não editáveis nesta fatia).
/// </summary>
public sealed record UpdateProfileRequest(
    DateOnly? BirthDate,
    string? Phone,
    string? AddressStreet,
    string? AddressCity,
    string? AddressState,
    string? AddressZipCode);

/// <summary>
/// Corpo de resposta de <c>GET</c>/<c>PUT /api/v1/me/profile</c>. Nunca
/// expõe e-mail (o módulo Users não pode ler <c>ApplicationUser.Email</c>);
/// <c>PhotoUrl</c> é a URL pública da foto (spec 0034) ou <c>null</c>; <c>DisplayName</c> é
/// computado (R6) — única superfície pensada para exposição pública futura
/// (plano, "Riscos e rollback"). Este DTO nunca deve ser reaproveitado por um
/// endpoint público fora de <see cref="MeController"/> sem revisão explícita.
/// </summary>
public sealed record ProfileResponse(
    Guid Id,
    string FullName,
    string DisplayName,
    string? PhotoUrl,
    DateOnly? BirthDate,
    string? Phone,
    string? AddressStreet,
    string? AddressCity,
    string? AddressState,
    string? AddressZipCode)
{
    public static ProfileResponse FromResult(ProfileResult result) => new(
        result.Id,
        result.FullName,
        result.DisplayName,
        result.PhotoUrl,
        result.BirthDate,
        result.Phone,
        result.AddressStreet,
        result.AddressCity,
        result.AddressState,
        result.AddressZipCode);
}

/// <summary>
/// Request de <c>PUT /api/v1/me/preferences</c>. Substituição completa do
/// conjunto de preferências — enviar uma lista vazia ou omitida limpa o valor
/// salvo. Listas de enum chegam como <c>List&lt;string&gt;</c> (nomes do
/// enum, não inteiros — plano, "Armazenamento dos campos de lista").
/// </summary>
public sealed record UpdatePreferencesRequest(
    List<string>? PreferredSportCategories,
    List<string>? PreferredCompetitionLevels,
    int? MinPreferredAge,
    int? MaxPreferredAge,
    int? MaxDistanceKm,
    List<string>? AvailableWeekdays,
    List<string>? PreferredTimesOfDay);

/// <summary>
/// Corpo de resposta de <c>GET</c>/<c>PUT /api/v1/me/preferences</c>. Listas
/// de enum sempre presentes (nunca <c>null</c>) — vazias quando o usuário não
/// tem preferência definida para aquele campo.
/// </summary>
public sealed record PreferencesResponse(
    Guid Id,
    IReadOnlyList<string> PreferredSportCategories,
    IReadOnlyList<string> PreferredCompetitionLevels,
    int? MinPreferredAge,
    int? MaxPreferredAge,
    int? MaxDistanceKm,
    IReadOnlyList<string> AvailableWeekdays,
    IReadOnlyList<string> PreferredTimesOfDay)
{
    public static PreferencesResponse FromResult(PreferencesResult result) => new(
        result.Id,
        result.PreferredSportCategories,
        result.PreferredCompetitionLevels,
        result.MinPreferredAge,
        result.MaxPreferredAge,
        result.MaxDistanceKm,
        result.AvailableWeekdays,
        result.PreferredTimesOfDay);
}

/// <summary>Corpo de sucesso de <c>PUT /api/v1/me/profile/photo</c> (200).</summary>
/// <param name="PhotoUrl">URL pública da foto nova.</param>
public sealed record ProfilePhotoResponse(string? PhotoUrl);

/// <summary>Limites do upload da foto de perfil (spec 0034): mesmos da capa, via contrato de Media.</summary>
internal static class ProfilePhotoRequestLimits
{
    /// <summary>Arquivo: 5 MB.</summary>
    public const int MaxFileBytes = Fecha11.Shared.Contracts.Media.ImageLimits.MaxBytes;

    /// <summary>Corpo inteiro (arquivo + envelope multipart): 5,5 MB.</summary>
    public const int MaxRequestBytes = MaxFileBytes + 512 * 1024;
}

/// <summary>
/// Impede o MVC de ler o formulário durante o model binding: a leitura é feita sob demanda
/// no caso de uso (depois de confirmar o perfil), então 413 e 400 saem com os códigos do
/// domínio em vez do 400 genérico de validação. Cópia interna da de Matches (módulos não se
/// referenciam).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class DisableFormValueModelBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        factories.RemoveType<FormValueProviderFactory>();
        factories.RemoveType<FormFileValueProviderFactory>();
        factories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
