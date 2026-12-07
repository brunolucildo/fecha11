using System.Security.Claims;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Matches.Presentation.Controllers;

/// <summary>
/// Endpoints de partida (módulo Matches). Fatia 1 (spec 0006) cobre a criação
/// (R1–R7, R11); fatia 2 cobre edição (R8, R11) e cancelamento (R9),
/// restritos ao organizador (R10).
///
/// Controller fino (`.docs/DEVELOPMENT.md`/`.docs/ARCHITECTURE.md`): só valida
/// o request (model binding + <c>required</c>), chama o caso de uso e traduz
/// o resultado em <c>IActionResult</c>/Problem Details — nenhuma orquestração
/// mora aqui. <c>OrganizerId</c> sempre do claim do JWT (nunca aceito no
/// body, R2/R10), mesmo padrão de <c>ClaimTypes.NameIdentifier</c> usado por
/// <c>MeController</c>/<c>AuthController</c> (módulo Identity).
/// </summary>
[ApiController]
[Route("api/v1/matches")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MatchesController(
    CreateMatchUseCase createMatchUseCase,
    UpdateMatchUseCase updateMatchUseCase,
    CancelMatchUseCase cancelMatchUseCase,
    ListMatchesUseCase listMatchesUseCase) : ControllerBase
{
    /// <summary>
    /// Listar ocorrências futuras/ativas, paginadas e ordenadas por data
    /// crescente (R1–R5, spec 0007) — orquestração em
    /// <see cref="ListMatchesUseCase"/>. <c>page</c>/<c>pageSize</c> inválidos
    /// são normalizados pelo caso de uso, nunca <c>400</c> (rota de leitura,
    /// sem efeito colateral). Sem rate limit dedicado (plano, "Decisões e
    /// premissas"): leitura autenticada, não sensível a custo externo.
    ///
    /// Binding como <c>string?</c> (não <c>int</c>) de propósito: com
    /// parâmetro <c>int</c>, um valor não numérico (ex. <c>page=abc</c>) falha
    /// no model binding do ASP.NET Core e o <c>[ApiController]</c> devolve
    /// <c>400</c> automático antes mesmo deste método rodar — nunca chega a
    /// <see cref="ListMatchesUseCase"/> para ser normalizado (R2). Parseando
    /// manualmente aqui, um valor não numérico vira o sentinela <c>0</c>, que
    /// <see cref="ListMatchesUseCase"/> já normaliza como <c>page &lt; 1</c>/
    /// <c>pageSize &lt; 1</c> (mesmo tratamento do caso numérico fora da
    /// faixa, ex. <c>page=0</c>).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ListMatchesResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll([FromQuery] string? page = null, [FromQuery] string? pageSize = null, CancellationToken cancellationToken = default)
    {
        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var result = await listMatchesUseCase.ExecuteAsync(new ListMatchesInput(parsedPage, parsedPageSize), cancellationToken);

        return Ok(new ListMatchesResponse(
            result.Items.Select(ToResponse).ToList(),
            result.Page,
            result.PageSize,
            result.TotalCount,
            result.HasNextPage));
    }

    /// <summary>
    /// Criar partida (R1–R7, R11) — orquestração em <see cref="CreateMatchUseCase"/>.
    /// Rate limit dedicado (<see cref="RateLimiterPolicyNames.MatchMutations"/>):
    /// toda chamada bem-sucedida de validação chama a Geocoding API, que tem
    /// custo/cota.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.MatchMutations)]
    [ProducesResponseType(typeof(MatchResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create(CreateMatchRequest request, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        CreateMatchResult result;

        try
        {
            result = await createMatchUseCase.ExecuteAsync(
                new CreateMatchInput(
                    organizerId,
                    request.Name,
                    request.Description,
                    request.SportCategoryId,
                    request.CompetitionLevelId,
                    request.MinAge,
                    request.MaxAge,
                    request.IsFree,
                    request.PricePerParticipant,
                    request.ApprovalMode,
                    request.AdditionalInstructions,
                    request.StartsAt,
                    request.EndsAt,
                    request.TotalCapacity,
                    request.MinimumPlayers,
                    request.AddressStreet,
                    request.AddressNeighborhood,
                    request.AddressCity,
                    request.AddressState,
                    request.AddressZipCode),
                cancellationToken);
        }
        catch (GeocodingUnavailableException)
        {
            return GeocodingUnavailableProblem();
        }

        switch (result.Outcome)
        {
            case CreateMatchOutcome.Created:
                return StatusCode(StatusCodes.Status201Created, ToResponse(result.Match!, result.Occurrence!, result.Location!));

            case CreateMatchOutcome.InvalidSportCategory:
                return InvalidSportCategoryProblem();

            case CreateMatchOutcome.InvalidCompetitionLevel:
                return InvalidCompetitionLevelProblem();

            case CreateMatchOutcome.AddressNotGeocoded:
                return AddressNotGeocodedProblem();

            default:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Field, error.Message);
                }

                return ValidationProblem(ModelState);
        }
    }

    /// <summary>
    /// Editar partida (R8, R10, R11) — orquestração em
    /// <see cref="UpdateMatchUseCase"/>. Reaproveita <see cref="CreateMatchRequest"/>
    /// como corpo (mesmos campos editáveis <c>required</c> do plano,
    /// "Semântica do PATCH") — campo obrigatório ausente já é <c>400</c>
    /// automático via model binding, antes mesmo deste método rodar. Ordem
    /// das checagens (plano, "Ordem das checagens em PATCH/cancel"):
    /// <c>404</c> → <c>403</c> → <c>409</c>
    /// (<c>match-cancelled</c>/<c>occurrence-already-started</c>) →
    /// <c>400</c> (validações de negócio).
    /// </summary>
    [HttpPatch("{id:guid}")]
    [EnableRateLimiting(RateLimiterPolicyNames.MatchMutations)]
    [ProducesResponseType(typeof(MatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Update(Guid id, CreateMatchRequest request, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        UpdateMatchResult result;

        try
        {
            result = await updateMatchUseCase.ExecuteAsync(
                new UpdateMatchInput(
                    id,
                    organizerId,
                    request.Name,
                    request.Description,
                    request.SportCategoryId,
                    request.CompetitionLevelId,
                    request.MinAge,
                    request.MaxAge,
                    request.IsFree,
                    request.PricePerParticipant,
                    request.ApprovalMode,
                    request.AdditionalInstructions,
                    request.StartsAt,
                    request.EndsAt,
                    request.TotalCapacity,
                    request.MinimumPlayers,
                    request.AddressStreet,
                    request.AddressNeighborhood,
                    request.AddressCity,
                    request.AddressState,
                    request.AddressZipCode),
                cancellationToken);
        }
        catch (GeocodingUnavailableException)
        {
            return GeocodingUnavailableProblem();
        }

        switch (result.Outcome)
        {
            case UpdateMatchOutcome.Updated:
                return Ok(ToResponse(result.Match!, result.Occurrence!, result.Location!));

            case UpdateMatchOutcome.NotFound:
                return MatchNotFoundProblem();

            case UpdateMatchOutcome.Forbidden:
                return NotOrganizerProblem();

            case UpdateMatchOutcome.MatchCancelled:
                return MatchCancelledProblem();

            case UpdateMatchOutcome.OccurrenceAlreadyStarted:
                return OccurrenceAlreadyStartedProblem();

            case UpdateMatchOutcome.InvalidSportCategory:
                return InvalidSportCategoryProblem();

            case UpdateMatchOutcome.InvalidCompetitionLevel:
                return InvalidCompetitionLevelProblem();

            case UpdateMatchOutcome.AddressNotGeocoded:
                return AddressNotGeocodedProblem();

            default:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Field, error.Message);
                }

                return ValidationProblem(ModelState);
        }
    }

    /// <summary>
    /// Cancelar partida (R9, R10) — orquestração em
    /// <see cref="CancelMatchUseCase"/>. Idempotente: chamar de novo numa
    /// partida já cancelada continua devolvendo <c>200</c>, sem efeito
    /// adicional. Permitido mesmo depois de a ocorrência já ter
    /// começado/passado (decisão do plano, diferente de editar) — por isso
    /// não revalida datas nem chama o geocodificador. Sem rate limit
    /// dedicado: não chama o Google Maps.
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(MatchCancelResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await cancelMatchUseCase.ExecuteAsync(new CancelMatchInput(id, organizerId), cancellationToken);

        return result.Outcome switch
        {
            CancelMatchOutcome.Cancelled => Ok(new MatchCancelResponse(
                result.Match!.Id,
                result.Match.Status.ToString(),
                result.Occurrence!.Status.ToString())),
            CancelMatchOutcome.Forbidden => NotOrganizerProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    private static MatchResponse ToResponse(Match match, MatchOccurrence occurrence, MatchLocation location)
    {
        return new MatchResponse(
            match.Id,
            match.Name,
            match.Description,
            match.SportCategoryId,
            match.CompetitionLevelId,
            match.MinAge,
            match.MaxAge,
            match.IsFree,
            match.PricePerParticipant,
            match.ApprovalMode.ToString(),
            match.AdditionalInstructions,
            match.Status.ToString(),
            occurrence.StartsAt,
            occurrence.EndsAt,
            occurrence.TotalCapacity,
            occurrence.MinimumPlayers,
            location.AddressStreet,
            location.AddressNeighborhood,
            location.AddressCity,
            location.AddressState,
            location.AddressZipCode,
            MatchCoverImage.FallbackUrl);
    }

    /// <summary>
    /// <c>CoverImageUrl</c> vem da mesma constante de fallback de
    /// <see cref="ToResponse(Match, MatchOccurrence, MatchLocation)"/> (R7,
    /// spec 0006) — o caso de uso (Application) não toca
    /// <see cref="MatchCoverImage"/>, só o controller.
    /// </summary>
    private static MatchListItemResponse ToResponse(MatchListItem item)
    {
        return new MatchListItemResponse(
            item.MatchId,
            item.OccurrenceId,
            item.Name,
            item.SportCategoryId,
            item.CompetitionLevelId,
            item.StartsAt,
            item.EndsAt,
            item.IsFree,
            item.PricePerParticipant,
            item.TotalCapacity,
            item.AvailableSlots,
            MatchCoverImage.FallbackUrl);
    }

    /// <summary>400 "invalid-sport-category" — categoria esportiva não existe no banco (R1/contratos de dados).</summary>
    private ObjectResult InvalidSportCategoryProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-sport-category",
        title: "Categoria esportiva inválida",
        detail: "A categoria esportiva informada não existe.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>400 "invalid-competition-level" — nível de competição não existe no banco (R1/contratos de dados).</summary>
    private ObjectResult InvalidCompetitionLevelProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-competition-level",
        title: "Nível de competição inválido",
        detail: "O nível de competição informado não existe.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>400 "address-not-geocoded" (R11) — Google Maps devolveu ZERO_RESULTS, problema do endereço informado.</summary>
    private ObjectResult AddressNotGeocodedProblem() => Problem(
        type: "https://fecha11.app/errors/address-not-geocoded",
        title: "Endereço não encontrado",
        detail: "Não foi possível localizar o endereço informado. Revise os dados e tente novamente.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>503 "geocoding-unavailable" (R11) — falha do serviço, nunca confundida com endereço inválido.</summary>
    private ObjectResult GeocodingUnavailableProblem() => Problem(
        type: "https://fecha11.app/errors/geocoding-unavailable",
        title: "Serviço de geocodificação indisponível",
        detail: "Não foi possível geocodificar o endereço no momento. Tente novamente em instantes.",
        statusCode: StatusCodes.Status503ServiceUnavailable);

    /// <summary>404 "match-not-found" (R8/R9) — <c>id</c> da rota não corresponde a nenhuma partida.</summary>
    private ObjectResult MatchNotFoundProblem() => Problem(
        type: "https://fecha11.app/errors/match-not-found",
        title: "Partida não encontrada",
        detail: "A partida informada não existe.",
        statusCode: StatusCodes.Status404NotFound);

    /// <summary>403 "not-organizer" (R10) — chamador autenticado não é o organizador da partida.</summary>
    private ObjectResult NotOrganizerProblem() => Problem(
        type: "https://fecha11.app/errors/not-organizer",
        title: "Acesso negado",
        detail: "Só o organizador da partida pode editá-la ou cancelá-la.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>409 "match-cancelled" (R8) — não é possível editar uma partida já cancelada.</summary>
    private ObjectResult MatchCancelledProblem() => Problem(
        type: "https://fecha11.app/errors/match-cancelled",
        title: "Partida cancelada",
        detail: "Não é possível editar uma partida cancelada.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "occurrence-already-started" (R8) — não é possível editar uma partida cuja ocorrência já começou/passou.</summary>
    private ObjectResult OccurrenceAlreadyStartedProblem() => Problem(
        type: "https://fecha11.app/errors/occurrence-already-started",
        title: "Ocorrência já iniciada",
        detail: "Não é possível editar uma partida cuja ocorrência já começou.",
        statusCode: StatusCodes.Status409Conflict);
}

/// <summary>
/// Corpo de <c>POST /api/v1/matches</c> e, reaproveitado sem alteração (mesmos
/// campos editáveis, plano "Semântica do PATCH"), de
/// <c>PATCH /api/v1/matches/{id}</c>. Campos obrigatórios marcados com
/// <c>required</c> (C#): a ausência no JSON vira <c>JsonException</c> na
/// desserialização, que o <c>[ApiController]</c> converte automaticamente em
/// <c>400 ValidationProblemDetails</c> — mesmo mecanismo vale para os dois
/// verbos. <c>ApprovalMode</c> chega como <c>string</c> (não o enum
/// diretamente) para não admitir um default silencioso (R6) — validado em
/// <see cref="MatchFieldValidation"/>, compartilhado por
/// <see cref="CreateMatchUseCase"/> e <see cref="UpdateMatchUseCase"/>.
/// </summary>
public sealed record CreateMatchRequest
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    public required string SportCategoryId { get; init; }

    public required string CompetitionLevelId { get; init; }

    public int? MinAge { get; init; }

    public int? MaxAge { get; init; }

    public required bool IsFree { get; init; }

    public decimal? PricePerParticipant { get; init; }

    public required string ApprovalMode { get; init; }

    public string? AdditionalInstructions { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    public required int TotalCapacity { get; init; }

    public required int MinimumPlayers { get; init; }

    public required string AddressStreet { get; init; }

    public required string AddressNeighborhood { get; init; }

    public required string AddressCity { get; init; }

    public required string AddressState { get; init; }

    public required string AddressZipCode { get; init; }
}

/// <summary>
/// Corpo de sucesso de <c>POST /api/v1/matches</c> (201) e de
/// <c>PATCH /api/v1/matches/{id}</c> (200). <c>CoverImageUrl</c> é a
/// constante de fallback (R7) — nunca uma coluna persistida.
/// </summary>
public sealed record MatchResponse(
    Guid Id,
    string Name,
    string? Description,
    string SportCategoryId,
    string CompetitionLevelId,
    int? MinAge,
    int? MaxAge,
    bool IsFree,
    decimal? PricePerParticipant,
    string ApprovalMode,
    string? AdditionalInstructions,
    string Status,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalCapacity,
    int MinimumPlayers,
    string AddressStreet,
    string AddressNeighborhood,
    string AddressCity,
    string AddressState,
    string AddressZipCode,
    string CoverImageUrl);

/// <summary>
/// Corpo de sucesso de <c>POST /api/v1/matches/{id}/cancel</c> (200, R9) —
/// <see cref="Status"/>/<see cref="OccurrenceStatus"/> sempre
/// <c>"Cancelled"</c> numa resposta de sucesso (idempotente).
/// </summary>
public sealed record MatchCancelResponse(Guid Id, string Status, string OccurrenceStatus);

/// <summary>Corpo de sucesso de <c>GET /api/v1/matches</c> (200, R1–R5, spec 0007) — página de ocorrências futuras/ativas, ordenadas por data crescente.</summary>
public sealed record ListMatchesResponse(
    IReadOnlyList<MatchListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasNextPage);

/// <summary>Um item da listagem (R4) — card de partida.</summary>
public sealed record MatchListItemResponse(
    Guid MatchId,
    Guid OccurrenceId,
    string Name,
    string SportCategoryId,
    string CompetitionLevelId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsFree,
    decimal? PricePerParticipant,
    int TotalCapacity,
    int AvailableSlots,
    string CoverImageUrl);
