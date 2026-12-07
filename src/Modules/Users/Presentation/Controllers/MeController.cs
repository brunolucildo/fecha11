using System.Security.Claims;
using Fecha11.Modules.Users.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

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
/// Sem <c>[EnableRateLimiting]</c> nesta spec (decisão do plano — não são
/// endpoints sensíveis a força bruta).
/// </summary>
[ApiController]
[Route("api/v1/me")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MeController(
    GetUserProfileUseCase getUserProfileUseCase,
    UpdateUserProfileUseCase updateUserProfileUseCase,
    GetUserPreferencesUseCase getUserPreferencesUseCase,
    UpdateUserPreferencesUseCase updateUserPreferencesUseCase) : ControllerBase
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
/// <c>PhotoUrl</c> é sempre <c>null</c> nesta fatia; <c>DisplayName</c> é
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
