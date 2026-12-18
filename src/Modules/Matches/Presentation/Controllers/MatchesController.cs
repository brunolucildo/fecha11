using Fecha11.Shared.Contracts.Reviews;
using System.Globalization;
using System.Security.Claims;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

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
    RegenerateShareCodeUseCase regenerateShareCodeUseCase,
    UpdateOccurrenceUseCase updateOccurrenceUseCase,
    CancelOccurrenceUseCase cancelOccurrenceUseCase,
    UpdateSeriesUseCase updateSeriesUseCase,
    CancelSeriesUseCase cancelSeriesUseCase,
    ListMatchesUseCase listMatchesUseCase,
    SearchMatchLocationUseCase searchMatchLocationUseCase,
    GetMatchDetailsUseCase getMatchDetailsUseCase,
    GetMatchPreviewUseCase getMatchPreviewUseCase,
    GetSharedMatchUseCase getSharedMatchUseCase,
    CoverImageUrlBuilder coverImageUrlBuilder,
    UploadMatchImageUseCase uploadMatchImageUseCase,
    RemoveMatchImageUseCase removeMatchImageUseCase,
    LookupPlaceImageUseCase lookupPlaceImageUseCase,
    SelectPlaceImageUseCase selectPlaceImageUseCase,
    GetPlaceImageUseCase getPlaceImageUseCase,
    IAuthorizationService authorizationService) : ControllerBase
{
    /// <summary>
    /// R4 (spec 0031) — porta de entrada das rotas públicas (<c>GET /matches</c>,
    /// <c>POST /matches/search-location</c>), que são <c>[AllowAnonymous]</c> mas
    /// continuam exigindo e-mail verificado de quem se identifica. Regras: sem
    /// cabeçalho <c>Authorization</c> (ausência, não valor vazio) = anônimo
    /// (devolve <c>null</c>, segue); cabeçalho presente (mesmo vazio) e token não autenticado = <c>401</c> (o
    /// <c>OnChallenge</c> do JWT emite o Problem Details <c>unauthenticated</c> e
    /// o <c>WWW-Authenticate</c>); autenticado sem e-mail verificado = <c>403</c>
    /// Problem Details <c>email-not-verified</c> (mesmo type/title/detail do
    /// handler do módulo Identity, que aqui não pode ser referenciado, ADR
    /// 0003/0007 — por isso não se usa <c>Forbid()</c>).
    /// </summary>
    /// <returns>A resposta de falha, ou <c>null</c> quando a requisição pode seguir.</returns>
    private async Task<IActionResult?> RejectIfIdentifiedButNotAllowedAsync()
    {
        if (!Request.Headers.ContainsKey(HeaderNames.Authorization))
        {
            return null;
        }

        if (User.Identity?.IsAuthenticated != true)
        {
            return Challenge();
        }

        var authorization = await authorizationService.AuthorizeAsync(User, Policies.EmailVerified);

        return authorization.Succeeded
            ? null
            : Problem(
                type: "https://fecha11.app/errors/email-not-verified",
                title: "E-mail não verificado",
                detail: "Confirme seu e-mail para acessar este recurso.",
                statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>
    /// Prévia pública (R7, spec 0009 — fatia 1b) — orquestração em
    /// <see cref="GetMatchPreviewUseCase"/>. Única rota anônima do controller:
    /// <c>[AllowAnonymous]</c> no método sobrepõe o
    /// <c>[Authorize(Policy = ...)]</c> da classe. Só nome, categoria, data e
    /// capa (alimenta as meta tags Open Graph); nunca descrição, organizador,
    /// nível, preço nem localização. <c>404</c> para inexistente <b>e</b>
    /// cancelada, com corpo idêntico (evita enumeração de estado). Aceita
    /// <c>occurrenceId</c> (spec 0013; <c>string?</c>: inválido ou de outra
    /// partida também é <c>404</c>) e devolve o início da ocorrência escolhida,
    /// sem lista de datas. Rate limit por IP
    /// (<see cref="RateLimiterPolicyNames.MatchPreview"/>).
    /// </summary>
    [HttpGet("{id:guid}/preview")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.MatchPreview)]
    [ProducesResponseType(typeof(MatchPreviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GetPreview(
        Guid id,
        [FromQuery] string? occurrenceId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await getMatchPreviewUseCase.ExecuteAsync(new GetMatchPreviewInput(id, RequestedOccurrenceId(occurrenceId)), cancellationToken);

        return result.Outcome == GetMatchPreviewOutcome.Found
            ? Ok(new MatchPreviewResponse(
                result.Preview!.Name,
                result.Preview.SportCategoryId,
                result.Preview.StartsAt,
                coverImageUrlBuilder.Build(result.Preview.CoverImageSource, result.Preview.CoverImageKey)))
            : MatchNotFoundProblem();
    }

    /// <summary>
    /// Página pública do link curto (spec 0038, R3–R5, R13) — orquestração em
    /// <see cref="GetSharedMatchUseCase"/>. Anônima e sem restrição de rota em <c>code</c>:
    /// código mal formado, inexistente e de partida cancelada voltam o mesmo <c>404</c>
    /// (corpo idêntico ao do preview). Token inválido é ignorado (responde como anônimo).
    /// Projeção restrita (<see cref="SharedMatchResponse"/>). Rate limit por IP
    /// (<see cref="RateLimiterPolicyNames.PublicShare"/>).
    /// </summary>
    [HttpGet("share/{code}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.PublicShare)]
    [ProducesResponseType(typeof(SharedMatchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GetShared(
        string code,
        [FromQuery] string? occurrenceId = null,
        CancellationToken cancellationToken = default)
    {
        var result = await getSharedMatchUseCase.ExecuteAsync(new GetSharedMatchInput(code, RequestedOccurrenceId(occurrenceId)), cancellationToken);

        if (result.Outcome != GetSharedMatchOutcome.Found)
        {
            return MatchNotFoundProblem();
        }

        var shared = result.Match!;
        return Ok(new SharedMatchResponse(
            shared.MatchId,
            shared.OccurrenceId,
            shared.Name,
            shared.SportCategoryId,
            shared.CompetitionLevelId,
            shared.StartsAt,
            shared.EndsAt,
            shared.IsFree,
            shared.PricePerParticipant,
            shared.TotalCapacity,
            shared.AvailableSlots,
            coverImageUrlBuilder.Build(shared.CoverImageSource, shared.CoverImageKey),
            ToRatingResponse(shared.OrganizerRating),
            shared.Neighborhood,
            shared.City,
            shared.State,
            shared.OccurrenceStatus,
            shared.NextOccurrenceId));
    }

    /// <summary>
    /// Detalhes de uma partida (R1–R3, R6, spec 0009 — fatia 1a) —
    /// orquestração em <see cref="GetMatchDetailsUseCase"/>. Qualquer usuário
    /// com e-mail verificado vê qualquer partida ativa. A localização é
    /// aproximada (bairro/cidade/UF + <c>distanceKm</c> quando o cliente envia
    /// <c>latitude</c>/<c>longitude</c>); rua e CEP (<c>address</c>) só vão
    /// para o dono de reserva <c>Confirmed</c> (organizador sempre), e
    /// coordenadas, e-mail e <c>OrganizerId</c> nunca aparecem. <c>latitude</c>/<c>longitude</c>
    /// seguem a regra da listagem (só valem os dois juntos e válidos; caso
    /// contrário são ignorados, nunca <c>400</c> — rota de leitura), por isso
    /// chegam como <c>string?</c>. <c>404</c> inexistente, <c>410</c>
    /// cancelada (a tela distingue os dois textos). <c>occurrenceId</c> (spec
    /// 0013, também <c>string?</c>) escolhe a data; inválido, inexistente ou de
    /// outra partida é <c>404</c> <c>match-not-found</c>; ausente, vale a
    /// próxima ocorrência ativa (ou a última).
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(MatchDetailsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status410Gone)]
    public async Task<IActionResult> GetById(
        Guid id,
        [FromQuery] string? latitude = null,
        [FromQuery] string? longitude = null,
        [FromQuery] string? occurrenceId = null,
        CancellationToken cancellationToken = default)
    {
        var (parsedLatitude, parsedLongitude) = ParseLocation(latitude, longitude);
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await getMatchDetailsUseCase.ExecuteAsync(
            new GetMatchDetailsInput(id, userId, parsedLatitude, parsedLongitude, RequestedOccurrenceId(occurrenceId)),
            cancellationToken);

        return result.Outcome switch
        {
            GetMatchDetailsOutcome.Found => Ok(ToResponse(result.Details!)),
            GetMatchDetailsOutcome.Cancelled => MatchCancelledGoneProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Listar ocorrências futuras/ativas, paginadas, filtradas e ordenadas
    /// (R1–R5 spec 0007; R5–R13 spec 0008, fatia 1a — filtros não geográficos)
    /// — orquestração em <see cref="ListMatchesUseCase"/>. Todo parâmetro
    /// inválido é normalizado (ignorado/ajustado para o default), nunca
    /// <c>400</c> (rota de leitura, sem efeito colateral). Não sensível a custo
    /// externo (plano 0007); o rate limit da spec 0031 só vale para anônimos.
    ///
    /// Binding como <c>string?</c> (não <c>int</c>/<c>bool</c>/<c>enum</c>)
    /// de propósito, para todo parâmetro desta action: com um tipo nativo, um
    /// valor inválido (ex. <c>page=abc</c>, <c>sortBy=999</c>) falha no model
    /// binding do ASP.NET Core e o <c>[ApiController]</c> devolve <c>400</c>
    /// automático antes mesmo deste método rodar — nunca chega a ser
    /// normalizado (plano 0008, "Binding e normalização"). Parseando
    /// manualmente aqui, um valor inválido vira o sentinela/<c>null</c>
    /// equivalente a "parâmetro ausente", que <see cref="ListMatchesUseCase"/>
    /// (ou este método, para <c>page</c>/<c>pageSize</c>/idade) já trata.
    ///
    /// <c>lat</c>/<c>lng</c>/<c>radiusKm</c> (R1–R4, R13, spec 0008 — fatia
    /// 1b): <c>sortBy=distance</c> sem localização conhecida é repassado como
    /// <see cref="MatchSortOrder.Distance"/> e o caso de uso o trata como
    /// <see cref="MatchSortOrder.Soon"/> (sem localização, nunca erro).
    ///
    /// Spec 0031 (explorar sem conta): a rota é <c>[AllowAnonymous]</c> (R1). O
    /// anônimo recebe <see cref="PublicListMatchesResponse"/> — o mesmo item sem
    /// <c>latitude</c>/<c>longitude</c> (R2) e com <c>fromMyGroups</c> sempre
    /// <c>false</c>, ignorando o parâmetro (R15); o autenticado segue com o
    /// contrato de sempre (R3). Falhas de identificação seguem R4
    /// (<see cref="RejectIfIdentifiedButNotAllowedAsync"/>). Rate limit
    /// <see cref="RateLimiterPolicyNames.PublicMatchList"/> (R5: só anônimos
    /// contam). Resposta com <c>Cache-Control: no-store</c> e
    /// <c>Vary: Authorization</c> (R6).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.PublicMatchList)]
    [ProducesResponseType(typeof(ListMatchesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PublicListMatchesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null,
        [FromQuery] string? lat = null,
        [FromQuery] string? lng = null,
        [FromQuery] string? radiusKm = null,
        [FromQuery] string? sportCategoryId = null,
        [FromQuery] string? competitionLevelId = null,
        [FromQuery] string? minAge = null,
        [FromQuery] string? maxAge = null,
        [FromQuery] string? isFree = null,
        [FromQuery] string? hasAvailableSlots = null,
        [FromQuery] string? startsOnDate = null,
        [FromQuery] string? dayOfWeek = null,
        [FromQuery] string? timeOfDay = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? fromMyGroups = null,
        CancellationToken cancellationToken = default)
    {
        var rejection = await RejectIfIdentifiedButNotAllowedAsync();
        if (rejection is not null)
        {
            return rejection;
        }

        var isAnonymous = User.Identity?.IsAuthenticated != true;

        // R6 — a resposta depende de quem pergunta; nada de cache compartilhado.
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Append(HeaderNames.Vary, "Authorization");

        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var (parsedLatitude, parsedLongitude) = ParseLocation(lat, lng);
        var parsedRadiusKm = ParseRadiusKm(radiusKm);

        var sportCategoryIds = ParseCommaSeparatedList(sportCategoryId);
        var competitionLevelIds = ParseCommaSeparatedList(competitionLevelId);

        var (parsedMinAge, parsedMaxAge) = ParseAgeRange(minAge, maxAge);

        // R8/R9 — só a string exata "true" (ordinal, case-sensitive) vira
        // filtro ativo; qualquer outra coisa (incluindo "false") é "ausente".
        var parsedIsFree = string.Equals(isFree, "true", StringComparison.Ordinal) ? (bool?)true : null;
        var parsedHasAvailableSlots = string.Equals(hasAvailableSlots, "true", StringComparison.Ordinal) ? (bool?)true : null;

        var parsedStartsOnDate = DateOnly.TryParseExact(
            startsOnDate,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var startsOnDateValue)
            ? startsOnDateValue
            : (DateOnly?)null;

        var parsedDayOfWeek = ParseEnumByNameOnly<DayOfWeek>(dayOfWeek);
        var parsedTimeOfDay = ParseEnumByNameOnly<MatchTimeOfDay>(timeOfDay);
        var parsedSortBy = ParseEnumByNameOnly<MatchSortOrder>(sortBy) ?? MatchSortOrder.Soon;

        // R2/R15 — anônimo: sem usuário e sem filtro "dos meus grupos".
        var callerUserId = isAnonymous ? default : Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var onlyMyGroups = !isAnonymous && string.Equals(fromMyGroups, "true", StringComparison.Ordinal);

        var result = await listMatchesUseCase.ExecuteAsync(
            new ListMatchesInput(
                parsedPage,
                parsedPageSize,
                parsedLatitude,
                parsedLongitude,
                parsedRadiusKm,
                sportCategoryIds,
                competitionLevelIds,
                parsedMinAge,
                parsedMaxAge,
                parsedIsFree,
                parsedHasAvailableSlots,
                parsedStartsOnDate,
                parsedDayOfWeek,
                parsedTimeOfDay,
                parsedSortBy,
                callerUserId,
                onlyMyGroups),
            cancellationToken);

        if (isAnonymous)
        {
            return Ok(new PublicListMatchesResponse(
                result.Items.Select(ToPublicResponse).ToList(),
                result.Page,
                result.PageSize,
                result.TotalCount,
                result.HasNextPage));
        }

        return Ok(new ListMatchesResponse(
            result.Items.Select(ToResponse).ToList(),
            result.Page,
            result.PageSize,
            result.TotalCount,
            result.HasNextPage));
    }

    /// <summary>
    /// R5/R6 — <c>sportCategoryId</c>/<c>competitionLevelId</c> chegam como um
    /// único <c>string?</c> separado por vírgula (ex.
    /// <c>sportCategoryId=Futsal,Society</c>), nunca como múltiplos valores de
    /// query string (plano 0008, "Binding e normalização"). <c>null</c>
    /// quando o parâmetro não veio ou virou lista vazia após remover entradas
    /// em branco — um valor desconhecido dentro da lista é só mais um valor
    /// que o <c>Contains</c> do caso de uso não vai encontrar (sem invalidar
    /// os demais).
    /// </summary>
    private static IReadOnlyList<string>? ParseCommaSeparatedList(string? value)
    {
        var values = value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        return values is { Count: > 0 } ? values : null;
    }

    /// <summary>
    /// R7 — cada um de <c>minAge</c>/<c>maxAge</c> é parseado e validado
    /// (<c>[0,120]</c>) individualmente; se só um dos dois for válido, o outro
    /// assume o limite aberto correspondente (<c>0</c> para <c>minAge</c>
    /// ausente, <c>120</c> para <c>maxAge</c> ausente) — plano 0008,
    /// "Binding e normalização": "minAge sozinho = [minAge, ∞); maxAge
    /// sozinho = [0, maxAge]". Se os dois vierem válidos e
    /// <c>minAge &gt; maxAge</c>, ambos são descartados (filtro não
    /// aplicado), checado **antes** de preencher o limite aberto.
    /// </summary>
    private static (int? MinAge, int? MaxAge) ParseAgeRange(string? minAge, string? maxAge)
    {
        var parsedMinAge = int.TryParse(minAge, out var minAgeValue) && minAgeValue is >= 0 and <= 120
            ? minAgeValue
            : (int?)null;
        var parsedMaxAge = int.TryParse(maxAge, out var maxAgeValue) && maxAgeValue is >= 0 and <= 120
            ? maxAgeValue
            : (int?)null;

        if (parsedMinAge is not null && parsedMaxAge is not null && parsedMinAge > parsedMaxAge)
        {
            return (null, null);
        }

        if (parsedMinAge is not null && parsedMaxAge is null)
        {
            return (parsedMinAge, 120);
        }

        if (parsedMaxAge is not null && parsedMinAge is null)
        {
            return (0, parsedMaxAge);
        }

        return (parsedMinAge, parsedMaxAge);
    }

    /// <summary>
    /// R1–R4/R13 — <c>lat</c>/<c>lng</c>: cultura invariante obrigatória
    /// (senão <c>"-23.5505"</c> numa máquina pt-BR vira <c>-235505</c>) e
    /// <c>IsFinite</c> obrigatório (rejeita <c>NaN</c>/<c>Infinity</c>, que o
    /// <c>TryParse</c> sozinho aceitaria). Latitude válida só em
    /// <c>[-90,90]</c>; longitude só em <c>[-180,180]</c>. Se só um dos dois
    /// for válido, os dois viram <c>null</c> — localização conhecida é
    /// tudo-ou-nada (plano 0008, "Localização e raio"), diferente de
    /// <c>minAge</c>/<c>maxAge</c>.
    /// </summary>
    private static (double? Latitude, double? Longitude) ParseLocation(string? lat, string? lng)
    {
        var parsedLatitude = double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var latValue)
            && double.IsFinite(latValue) && latValue is >= -90 and <= 90
            ? latValue
            : (double?)null;

        var parsedLongitude = double.TryParse(lng, NumberStyles.Float, CultureInfo.InvariantCulture, out var lngValue)
            && double.IsFinite(lngValue) && lngValue is >= -180 and <= 180
            ? lngValue
            : (double?)null;

        return parsedLatitude is not null && parsedLongitude is not null
            ? (parsedLatitude, parsedLongitude)
            : (null, null);
    }

    /// <summary>
    /// R3 — <c>radiusKm</c> só é válido se for exatamente um de
    /// <c>{5,10,20,30,50}</c>; fora disso ou ausente vira <c>null</c> (o caso
    /// de uso aplica o default de 10 km quando a localização é conhecida —
    /// plano 0008, "Localização e raio").
    /// </summary>
    private static int? ParseRadiusKm(string? radiusKm) =>
        int.TryParse(radiusKm, NumberStyles.Integer, CultureInfo.InvariantCulture, out var radiusKmValue)
            && radiusKmValue is 5 or 10 or 20 or 30 or 50
            ? radiusKmValue
            : null;

    /// <summary>
    /// Parseia um enum só por nome exato de um membro (<c>StringComparison.Ordinal</c>,
    /// case-sensitive, sem trim implícito), nunca por valor numérico nem por
    /// combinação separada por vírgula. Usado por <c>dayOfWeek</c>,
    /// <c>timeOfDay</c> e <c>sortBy</c>.
    ///
    /// Não usa <c>Enum.TryParse</c>: mesmo num enum sem <c>[Flags]</c>,
    /// <c>Enum.TryParse</c> aceita uma lista separada por vírgula e combina os
    /// valores via OU binário (ex., em <c>System.DayOfWeek</c>,
    /// <c>"Monday,Tuesday"</c> vira <c>1|2=3</c>, que <c>Enum.IsDefined</c>
    /// aceita porque <c>Wednesday=3</c> existe — o filtro viraria
    /// silenciosamente "Wednesday"). Isso violaria a regra de binding do plano
    /// 0008: só o nome exato do enum, nunca combinação, nunca numérico.
    /// Comparando cada candidato contra <see cref="Enum.GetNames{TEnum}"/> por
    /// igualdade exata de string, essa combinação nunca é possível.
    /// </summary>
    private static T? ParseEnumByNameOnly<T>(string? value) where T : struct, Enum
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        foreach (var name in Enum.GetNames<T>())
        {
            if (string.Equals(name, value, StringComparison.Ordinal))
            {
                return Enum.Parse<T>(name);
            }
        }

        return null;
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
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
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
                    request.AddressZipCode,
                    request.RecurrenceType,
                    request.RecurrenceEndDate,
                    request.RecurrenceCount,
                    request.PrefilledSlots),
                cancellationToken);
        }
        catch (GeocodingUnavailableException)
        {
            return GeocodingUnavailableProblem();
        }

        switch (result.Outcome)
        {
            case CreateMatchOutcome.Created:
                return StatusCode(StatusCodes.Status201Created, ToResponse(result.Match!, result.Occurrences, result.Location!));

            case CreateMatchOutcome.InvalidSportCategory:
                return InvalidSportCategoryProblem();

            case CreateMatchOutcome.InvalidCompetitionLevel:
                return InvalidCompetitionLevelProblem();

            case CreateMatchOutcome.AddressNotGeocoded:
                return AddressNotGeocodedProblem();

            case CreateMatchOutcome.MatchLimitReached:
                return Problem(
                    type: "https://fecha11.app/errors/match-limit-reached",
                    title: "Limite de partidas atingido",
                    detail: $"Você já tem {result.Limit} partidas ativas. Assine o plano de organizador para criar partidas ilimitadas ou finalize/cancele uma das atuais.",
                    statusCode: StatusCodes.Status409Conflict);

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
    /// <see cref="UpdateMatchUseCase"/>. Usa <see cref="MatchFieldsRequest"/>
    /// como corpo (mesmos campos editáveis <c>required</c> do plano,
    /// "Semântica do PATCH"), sem os campos de recorrência — que só existem na
    /// criação e, se enviados, são ignorados como qualquer propriedade
    /// desconhecida — campo obrigatório ausente já é <c>400</c>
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
    public async Task<IActionResult> Update(Guid id, MatchFieldsRequest request, CancellationToken cancellationToken)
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
                return Ok(ToResponse(result.Match!, [result.Occurrence!], result.Location!));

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

            case UpdateMatchOutcome.CapacityBelowConfirmed:
                return CapacityBelowConfirmedProblem();

            case UpdateMatchOutcome.MatchFrozen:
                return MatchFrozenProblem();

            case UpdateMatchOutcome.SeriesScopeRequired:
                return SeriesScopeRequiredProblem("editar");

            case UpdateMatchOutcome.ConcurrentModification:
                return ConcurrentModificationProblem();

            default:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Field, error.Message);
                }

                return ValidationProblem(ModelState);
        }
    }

    /// <summary>
    /// Upload da capa própria (R1, R2, R5, R7; spec 0015) — <c>multipart/form-data</c> com o
    /// campo <c>file</c> (JPEG/PNG/WebP, até 5 MB). Ordem de checagens igual à de
    /// <c>UpdateMatch</c>: <c>404 → 403 → 409 → 400</c>; o corpo só é lido depois de
    /// confirmar que o chamador pode trocar a capa. Acima do limite do corpo a resposta é
    /// <c>413</c>. Antiforgery não se aplica (autenticação Bearer).
    /// </summary>
    [HttpPost("{id:guid}/image")]
    [EnableRateLimiting(RateLimiterPolicyNames.ImageUploads)]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(MatchImageRequestLimits.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MatchImageRequestLimits.MaxRequestBytes)]
    [ProducesResponseType(typeof(MatchCoverResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> UploadImage(Guid id, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var payloadTooLarge = false;

        var result = await uploadMatchImageUseCase.ExecuteAsync(
            id,
            organizerId,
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

                    if (file.Length > MatchImageRequestLimits.MaxFileBytes)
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

        return payloadTooLarge ? ImageTooLargeProblem() : CoverResult(result);
    }

    private static bool IsBodyTooLarge(Exception ex) =>
        ex is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }
        || (ex is InvalidDataException or BadHttpRequestException
            && (ex.Message.Contains("length limit", StringComparison.OrdinalIgnoreCase)
                || ex.InnerException is not null && IsBodyTooLarge(ex.InnerException)));

    /// <summary>Remove a capa e volta ao fallback da marca (R6, R7; spec 0015). Idempotente.</summary>
    [HttpDelete("{id:guid}/image")]
    [EnableRateLimiting(RateLimiterPolicyNames.ImageUploads)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RemoveImage(Guid id, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await removeMatchImageUseCase.ExecuteAsync(id, organizerId, cancellationToken);

        return result.Outcome == MatchCoverOutcome.Updated ? NoContent() : CoverResult(result);
    }

    /// <summary>
    /// "Usar imagem do local", passo 1 (R3, R4; spec 0015): sugere a foto do local pelo
    /// <b>endereço</b> da partida, com a atribuição do autor e um <c>selectionToken</c> (nada é gravado).
    /// </summary>
    [HttpPost("{id:guid}/image/place-lookup")]
    [EnableRateLimiting(RateLimiterPolicyNames.PlaceLookups)]
    [ProducesResponseType(typeof(PlaceLookupResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> LookupPlaceImage(Guid id, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await lookupPlaceImageUseCase.ExecuteAsync(id, organizerId, cancellationToken);

        return result.Outcome == PlaceImageOutcome.Ok
            ? Ok(new PlaceLookupResponse(
                result.Image!.PhotoUri,
                result.Image.Attributions.Select(a => new PlaceAttributionResponse(a.DisplayName, a.Uri)).ToList(),
                result.SelectionToken!))
            : PlaceFailure(result.Outcome);
    }

    /// <summary>"Usar imagem do local", passo 2 (R3, R4, R7; spec 0015): confirma com o <c>selectionToken</c>.</summary>
    [HttpPut("{id:guid}/image/place")]
    [EnableRateLimiting(RateLimiterPolicyNames.PlaceLookups)]
    [ProducesResponseType(typeof(MatchCoverResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SelectPlaceImage(Guid id, [FromBody] SelectPlaceImageRequest? request, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await selectPlaceImageUseCase.ExecuteAsync(id, organizerId, request?.SelectionToken, cancellationToken);

        return result.Outcome == PlaceImageOutcome.Ok
            ? Ok(new MatchCoverResponse(result.CoverImageUrl!, nameof(MatchCoverImageSource.GooglePlace)))
            : PlaceFailure(result.Outcome);
    }

    /// <summary>
    /// Foto do Google exibida nos detalhes (R4; spec 0015): busca de novo a foto e a atribuição a partir
    /// do <c>place_id</c> guardado. <c>Cache-Control: private</c> curto — a URL do Google é temporária.
    /// </summary>
    [HttpGet("{id:guid}/place-image")]
    [EnableRateLimiting(RateLimiterPolicyNames.PlaceImage)]
    [ProducesResponseType(typeof(PlaceImageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetPlaceImage(Guid id, CancellationToken cancellationToken)
    {
        var (outcome, image) = await getPlaceImageUseCase.ExecuteAsync(id, cancellationToken);
        if (outcome != PlaceImageOutcome.Ok)
        {
            return PlaceFailure(outcome);
        }

        Response.Headers.CacheControl = "private, max-age=120";
        return Ok(new PlaceImageResponse(
            image!.PhotoUri,
            image.Attributions.Select(a => new PlaceAttributionResponse(a.DisplayName, a.Uri)).ToList()));
    }

    private IActionResult PlaceFailure(PlaceImageOutcome outcome) => outcome switch
    {
        PlaceImageOutcome.NotFound => MatchNotFoundProblem(),
        PlaceImageOutcome.Forbidden => NotOrganizerProblem(),
        PlaceImageOutcome.MatchCancelled => MatchCancelledProblem(),
        PlaceImageOutcome.MatchEnded => MatchEndedProblem(),
        PlaceImageOutcome.CoverConflict => CoverConflictProblem(),
        PlaceImageOutcome.PlaceImageAlreadyUsed => Problem(
            type: "https://fecha11.app/errors/place-image-already-used",
            title: "Foto do local já usada nesta partida",
            detail: "A foto do local só pode ser usada uma vez por partida. Envie uma imagem própria ou use a capa padrão.",
            statusCode: StatusCodes.Status409Conflict),
        PlaceImageOutcome.InvalidSelection => Problem(
            type: "https://fecha11.app/errors/invalid-selection",
            title: "Seleção inválida",
            detail: "A seleção da imagem do local expirou ou não é válida. Busque a imagem de novo.",
            statusCode: StatusCodes.Status400BadRequest),
        PlaceImageOutcome.PlaceUnavailable => Problem(
            type: "https://fecha11.app/errors/place-lookup-unavailable",
            title: "Foto do local indisponível",
            detail: "Não foi possível buscar a foto do local agora. Tente novamente em instantes.",
            statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => Problem(
            type: "https://fecha11.app/errors/place-image-not-found",
            title: "Foto do local não encontrada",
            detail: "Não encontramos uma foto para o local desta partida.",
            statusCode: StatusCodes.Status404NotFound),
    };

    private IActionResult CoverResult(MatchCoverResult result) => result.Outcome switch
    {
        MatchCoverOutcome.Updated => Ok(new MatchCoverResponse(result.CoverImageUrl!, result.Source.ToString())),
        MatchCoverOutcome.NotFound => MatchNotFoundProblem(),
        MatchCoverOutcome.Forbidden => NotOrganizerProblem(),
        MatchCoverOutcome.MatchCancelled => MatchCancelledProblem(),
        MatchCoverOutcome.MatchEnded => MatchEndedProblem(),
        MatchCoverOutcome.CoverConflict => CoverConflictProblem(),
        MatchCoverOutcome.UnsupportedImageType => UnsupportedImageTypeProblem(),
        MatchCoverOutcome.ImageTooLarge => ImageTooLargeProblem(),
        MatchCoverOutcome.StorageUnavailable => ImageStorageUnavailableProblem(),
        _ => InvalidImageProblem(),
    };

    private ObjectResult InvalidImageProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-image",
        title: "Imagem inválida",
        detail: "O arquivo não é uma imagem válida (ou está corrompido). Envie uma foto JPEG, PNG ou WebP.",
        statusCode: StatusCodes.Status400BadRequest);

    private ObjectResult UnsupportedImageTypeProblem() => Problem(
        type: "https://fecha11.app/errors/unsupported-image-type",
        title: "Formato de imagem não suportado",
        detail: "Use uma imagem JPEG, PNG ou WebP (não animada).",
        statusCode: StatusCodes.Status400BadRequest);

    private ObjectResult ImageTooLargeProblem() => Problem(
        type: "https://fecha11.app/errors/image-too-large",
        title: "Imagem muito grande",
        detail: "A imagem pode ter no máximo 5 MB.",
        statusCode: StatusCodes.Status413PayloadTooLarge);

    private ObjectResult MatchEndedProblem() => Problem(
        type: "https://fecha11.app/errors/match-ended",
        title: "Partida encerrada",
        detail: "Não é possível alterar a capa de uma partida que já terminou.",
        statusCode: StatusCodes.Status409Conflict);

    private ObjectResult CoverConflictProblem() => Problem(
        type: "https://fecha11.app/errors/cover-conflict",
        title: "Capa alterada por outra requisição",
        detail: "A capa foi alterada por outra requisição. Tente novamente.",
        statusCode: StatusCodes.Status409Conflict);

    private ObjectResult ImageStorageUnavailableProblem() => Problem(
        type: "https://fecha11.app/errors/image-storage-unavailable",
        title: "Armazenamento de imagens indisponível",
        detail: "Não foi possível salvar a imagem agora. Tente novamente em instantes.",
        statusCode: StatusCodes.Status503ServiceUnavailable);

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
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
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
            CancelMatchOutcome.SeriesScopeRequired => SeriesScopeRequiredProblem("cancelar"),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Gerar novo link da partida (spec 0038, R18) — orquestração em
    /// <see cref="RegenerateShareCodeUseCase"/>. Sem corpo; <c>OrganizerId</c> do claim.
    /// O código antigo deixa de funcionar. Rate limit por usuário
    /// (<see cref="RateLimiterPolicyNames.ShareCodeRegeneration"/>).
    /// </summary>
    [HttpPost("{id:guid}/share-code/regenerate")]
    [EnableRateLimiting(RateLimiterPolicyNames.ShareCodeRegeneration)]
    [ProducesResponseType(typeof(RegenerateShareCodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RegenerateShareCode(Guid id, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await regenerateShareCodeUseCase.ExecuteAsync(
            new RegenerateShareCodeInput(id, organizerId),
            cancellationToken);

        return result.Outcome switch
        {
            RegenerateShareCodeOutcome.Regenerated => Ok(new RegenerateShareCodeResponse(result.ShareCode!)),
            RegenerateShareCodeOutcome.Forbidden => Problem(
                type: "https://fecha11.app/errors/not-organizer",
                title: "Acesso negado",
                detail: "Só o organizador pode gerar um novo link desta pelada.",
                statusCode: StatusCodes.Status403Forbidden),
            RegenerateShareCodeOutcome.MatchCancelled => Problem(
                type: "https://fecha11.app/errors/match-cancelled",
                title: "Partida cancelada",
                detail: "Não é possível gerar novo link de uma pelada cancelada.",
                statusCode: StatusCodes.Status409Conflict),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Editar uma única data (spec 0014, R1) — orquestração em
    /// <see cref="UpdateOccurrenceUseCase"/>. Só <c>startsAt</c>, <c>endsAt</c>,
    /// <c>totalCapacity</c> e <c>minimumPlayers</c> (obrigatórios) e <c>prefilledSlots</c> (opcional, spec 0033); nenhum
    /// outro campo nem outra data é tocado. Ordem: <c>404</c> → <c>403</c> →
    /// <c>400</c> → <c>409</c> (sob trava).
    /// </summary>
    [HttpPatch("{id:guid}/occurrences/{occurrenceId:guid}")]
    [EnableRateLimiting(RateLimiterPolicyNames.MatchMutations)]
    [ProducesResponseType(typeof(OccurrenceUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateOccurrence(
        Guid id,
        Guid occurrenceId,
        UpdateOccurrenceRequest request,
        CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await updateOccurrenceUseCase.ExecuteAsync(
            new UpdateOccurrenceInput(
                id,
                occurrenceId,
                organizerId,
                request.StartsAt,
                request.EndsAt,
                request.TotalCapacity,
                request.MinimumPlayers,
                request.PrefilledSlots),
            cancellationToken);

        switch (result.Outcome)
        {
            case UpdateOccurrenceOutcome.Updated:
                var occurrence = result.Occurrence!;
                return Ok(new OccurrenceUpdateResponse(
                    id,
                    new OccurrenceResponse(
                        occurrence.Id,
                        occurrence.StartsAt,
                        occurrence.EndsAt,
                        occurrence.TotalCapacity,
                        occurrence.MinimumPlayers,
                        occurrence.ConfirmedCount,
                        occurrence.Status.ToString(),
                        occurrence.ExternalConfirmedCount + 1)));

            case UpdateOccurrenceOutcome.NotFound:
                return MatchNotFoundProblem();

            case UpdateOccurrenceOutcome.Forbidden:
                return NotOrganizerProblem();

            case UpdateOccurrenceOutcome.MatchCancelled:
                return MatchCancelledProblem();

            case UpdateOccurrenceOutcome.OccurrenceCancelled:
                return OccurrenceCancelledProblem();

            case UpdateOccurrenceOutcome.OccurrenceAlreadyStarted:
                return OccurrenceAlreadyStartedProblem();

            case UpdateOccurrenceOutcome.CapacityBelowConfirmed:
                return CapacityBelowConfirmedProblem(result.Limit);

            case UpdateOccurrenceOutcome.PrefilledSlotsExceedCapacity:
                return PrefilledSlotsExceedCapacityProblem(result.Limit!.Value);

            case UpdateOccurrenceOutcome.MatchFrozen:
                return MatchFrozenProblem();

            default:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Field, error.Message);
                }

                return ValidationProblem(ModelState);
        }
    }

    /// <summary>
    /// Cancelar uma única data (spec 0014, R5) — orquestração em
    /// <see cref="CancelOccurrenceUseCase"/>. Idempotente, permitido também depois
    /// do início; a partida só vira <c>Cancelled</c> quando todas as datas ficam
    /// canceladas. Reservas não são tocadas. Sem rate limit: não chama o Google Maps.
    /// </summary>
    [HttpPost("{id:guid}/occurrences/{occurrenceId:guid}/cancel")]
    [ProducesResponseType(typeof(OccurrenceCancelResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelOccurrence(Guid id, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await cancelOccurrenceUseCase.ExecuteAsync(
            new CancelOccurrenceInput(id, occurrenceId, organizerId),
            cancellationToken);

        return result.Outcome switch
        {
            CancelOccurrenceOutcome.Cancelled => Ok(new OccurrenceCancelResponse(
                result.Match!.Id,
                result.Match.Status.ToString(),
                result.Occurrence!.Id,
                result.Occurrence.Status.ToString())),
            CancelOccurrenceOutcome.Forbidden => NotOrganizerProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Editar a série (spec 0014, R2/R3/R4/R6) — orquestração em
    /// <see cref="UpdateSeriesUseCase"/>. Corpo: substituição completa dos campos
    /// da partida e do endereço (todos obrigatórios, sem <c>startsAt</c>/<c>endsAt</c>)
    /// mais, opcionais, <c>startTime</c> (<c>HH:mm</c>, horário de Brasília) com
    /// <c>durationMinutes</c> (juntos), <c>totalCapacity</c> e <c>minimumPlayers</c>,
    /// aplicados só às datas futuras ativas elegíveis. <c>?dryRun=true</c> roda a
    /// mesma lógica sem persistir e sem geocodificar. Aceita partida de uma data.
    /// Ordem: <c>404</c> → <c>403</c> → <c>400</c> → <c>409</c>. Problem types
    /// <c>409</c>: <c>match-cancelled</c>, <c>no-future-occurrences</c>,
    /// <c>concurrent-modification</c> (endereço mudou entre a geocodificação e a
    /// trava; tente de novo) e <c>match-frozen</c> (campo congelado alterado com
    /// jogador confirmado em alguma data futura; nada é aplicado e a extensão
    /// <c>blockingOccurrences</c> lista <c>{ occurrenceId, startsAt }</c>).
    /// </summary>
    [HttpPatch("{id:guid}/series")]
    [EnableRateLimiting(RateLimiterPolicyNames.MatchMutations)]
    [ProducesResponseType(typeof(SeriesUpdateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> UpdateSeries(
        Guid id,
        UpdateSeriesRequest request,
        CancellationToken cancellationToken,
        [FromQuery] bool dryRun = false)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        UpdateSeriesResult result;

        try
        {
            result = await updateSeriesUseCase.ExecuteAsync(
                new UpdateSeriesInput(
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
                    request.AddressStreet,
                    request.AddressNeighborhood,
                    request.AddressCity,
                    request.AddressState,
                    request.AddressZipCode,
                    request.StartTime,
                    request.DurationMinutes,
                    request.TotalCapacity,
                    request.MinimumPlayers,
                    dryRun),
                cancellationToken);
        }
        catch (GeocodingUnavailableException)
        {
            return GeocodingUnavailableProblem();
        }

        switch (result.Outcome)
        {
            case UpdateSeriesOutcome.Updated:
                var match = result.Match!;
                var location = result.Location!;
                return Ok(new SeriesUpdateResponse(
                    result.DryRun,
                    new SeriesMatchResponse(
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
                        location.AddressStreet,
                        location.AddressNeighborhood,
                        location.AddressCity,
                        location.AddressState,
                        location.AddressZipCode),
                    result.Results));

            case UpdateSeriesOutcome.NotFound:
                return MatchNotFoundProblem();

            case UpdateSeriesOutcome.Forbidden:
                return NotOrganizerProblem();

            case UpdateSeriesOutcome.MatchCancelled:
                return MatchCancelledProblem();

            case UpdateSeriesOutcome.NoFutureOccurrences:
                return NoFutureOccurrencesProblem();

            case UpdateSeriesOutcome.ConcurrentModification:
                return ConcurrentModificationProblem();

            case UpdateSeriesOutcome.MatchFrozen:
                return SeriesMatchFrozenProblem(result.BlockingOccurrences);

            case UpdateSeriesOutcome.InvalidSportCategory:
                return InvalidSportCategoryProblem();

            case UpdateSeriesOutcome.InvalidCompetitionLevel:
                return InvalidCompetitionLevelProblem();

            case UpdateSeriesOutcome.AddressNotGeocoded:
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
    /// Cancelar a série (spec 0014, R4/R6) — orquestração em
    /// <see cref="CancelSeriesUseCase"/>. Cancela as datas futuras ativas; datas
    /// passadas não mudam e a partida só vira <c>Cancelled</c> se todas as datas
    /// ficarem canceladas. Idempotente; reservas não são tocadas.
    /// <c>?dryRun=true</c> devolve o mesmo formato sem persistir. Sem rate limit:
    /// não chama o Google Maps.
    /// </summary>
    [HttpPost("{id:guid}/series/cancel")]
    [ProducesResponseType(typeof(SeriesCancelResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelSeries(Guid id, CancellationToken cancellationToken, [FromQuery] bool dryRun = false)
    {
        var organizerId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await cancelSeriesUseCase.ExecuteAsync(new CancelSeriesInput(id, organizerId, dryRun), cancellationToken);

        return result.Outcome switch
        {
            CancelSeriesOutcome.Cancelled => Ok(new SeriesCancelResponse(
                result.DryRun,
                result.MatchStatus!.Value.ToString(),
                result.Cancelled)),
            CancelSeriesOutcome.Forbidden => NotOrganizerProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Busca manual de endereço (R2, spec 0008 — fatia 1b) — orquestração em
    /// <see cref="SearchMatchLocationUseCase"/>. <c>POST</c> com corpo (não
    /// <c>GET</c>+query string): o endereço buscado manualmente pode ser PII
    /// do próprio usuário (plano, "Usuários e permissões"/"PII em trânsito").
    /// Validação de tamanho (3–200 caracteres após trim) acontece aqui, antes
    /// de qualquer chamada ao geocodificador (0 chamadas para endereço
    /// inválido). Rate limit dedicado
    /// (<see cref="RateLimiterPolicyNames.LocationSearch"/>): protege a cota
    /// paga do Google Maps Geocoding.
    ///
    /// Spec 0031 (R1/R4): <c>[AllowAnonymous]</c> para o visitante localizar o
    /// próprio endereço; a mesma regra de identificação da listagem se aplica
    /// (<see cref="RejectIfIdentifiedButNotAllowedAsync"/>). A policy
    /// <c>LocationSearch</c> já particiona por usuário e, sem usuário, por IP.
    /// O endereço nunca é logado nem persistido.
    /// </summary>
    [HttpPost("search-location")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.LocationSearch)]
    [ProducesResponseType(typeof(SearchLocationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SearchLocation(SearchLocationRequest request, CancellationToken cancellationToken)
    {
        var rejection = await RejectIfIdentifiedButNotAllowedAsync();
        if (rejection is not null)
        {
            return rejection;
        }

        var trimmedAddress = request.Address?.Trim();

        if (string.IsNullOrEmpty(trimmedAddress) || trimmedAddress.Length is < 3 or > 200)
        {
            ModelState.AddModelError(nameof(SearchLocationRequest.Address), "O endereço deve ter entre 3 e 200 caracteres.");
            return ValidationProblem(ModelState);
        }

        SearchMatchLocationResult result;

        try
        {
            result = await searchMatchLocationUseCase.ExecuteAsync(
                new SearchMatchLocationInput(trimmedAddress),
                cancellationToken);
        }
        catch (GeocodingUnavailableException)
        {
            return GeocodingUnavailableProblem();
        }

        return result.Outcome switch
        {
            SearchMatchLocationOutcome.Found => Ok(new SearchLocationResponse(
                result.Location!.Latitude,
                result.Location.Longitude)),
            _ => AddressNotGeocodedProblem(),
        };
    }

    private MatchResponse ToResponse(Match match, IReadOnlyList<MatchOccurrence> occurrences, MatchLocation location)
    {
        var occurrence = occurrences[0];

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
            coverImageUrlBuilder.Build(match.CoverImageSource, match.CoverImageKey),
            occurrences.Count,
            occurrences
                .OrderBy(o => o.StartsAt)
                .Select(o => new MatchOccurrenceResponse(o.Id, o.StartsAt, o.EndsAt))
                .ToList(),
            match.ShareCode);
    }

    /// <summary>
    /// <c>CoverImageUrl</c> vem da mesma constante de fallback de
    /// <see cref="ToResponse(Match, IReadOnlyList{MatchOccurrence}, MatchLocation)"/> (R7,
    /// spec 0006) — o caso de uso (Application) não toca
    /// <see cref="MatchCoverImage"/>, só o controller.
    /// </summary>
    private MatchListItemResponse ToResponse(MatchListItem item)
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
            coverImageUrlBuilder.Build(item.CoverImageSource, item.CoverImageKey),
            item.DistanceKm,
            item.Latitude,
            item.Longitude,
            ToRatingResponse(item.OrganizerRating),
            item.FromMyGroups,
            item.IsFeatured);
    }

    /// <summary>
    /// Projeção anônima (R2, spec 0031): os mesmos campos de
    /// <see cref="ToResponse(MatchListItem)"/> sem <c>Latitude</c>/<c>Longitude</c>
    /// e com <c>FromMyGroups</c> sempre <c>false</c>.
    /// </summary>
    private PublicMatchListItemResponse ToPublicResponse(MatchListItem item) => new(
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
        coverImageUrlBuilder.Build(item.CoverImageSource, item.CoverImageKey),
        item.DistanceKm,
        ToRatingResponse(item.OrganizerRating),
        false,
        item.IsFeatured);

    private static OrganizerRatingResponse? ToRatingResponse(OrganizerRating? rating) =>
        rating is null ? null : new OrganizerRatingResponse(rating.Average, rating.Count);

    /// <summary>
    /// <c>CoverImageUrl</c> vem da constante de fallback; <c>AvailableSlots</c>
    /// (<c>TotalCapacity - ConfirmedCount</c>), <c>MyReservationStatus</c> e
    /// <c>Address</c> já chegam resolvidos do caso de uso (spec 0010).
    /// </summary>
    private MatchDetailsResponse ToResponse(MatchDetails details)
    {
        return new MatchDetailsResponse(
            details.MatchId,
            details.OccurrenceId,
            details.Name,
            details.Description,
            details.SportCategoryId,
            details.CompetitionLevelId,
            details.MinAge,
            details.MaxAge,
            details.IsFree,
            details.PricePerParticipant,
            details.ApprovalMode.ToString(),
            details.AdditionalInstructions,
            details.StartsAt,
            details.EndsAt,
            details.TotalCapacity,
            details.MinimumPlayers,
            details.AvailableSlots,
            details.ConfirmedCount,
            details.MyReservationStatus?.ToString(),
            details.MyReservationId,
            details.IsOrganizer,
            details.MyLastOutcome?.ToString(),
            details.OrganizerDisplayName,
            details.Neighborhood,
            details.City,
            details.State,
            details.Address is { } address ? new MatchAddressResponse(address.Street, address.ZipCode) : null,
            details.DistanceKm,
            coverImageUrlBuilder.Build(details.CoverImageSource, details.CoverImageKey),
            details.OccurrenceCount,
            details.Occurrences
                .Select(o => new MatchDetailsOccurrenceResponse(o.OccurrenceId, o.StartsAt, o.Status.ToString(), o.AvailableSlots, o.PrefilledSlots))
                .ToList(),
            details.OccurrenceStatus.ToString(),
            details.ShareCode,
            details.CoverImageSource.ToString(),
            details.IsOrganizer && details.PlaceImageUsed,
            ToRatingResponse(details.OrganizerRating),
            details.MyPaymentStatus?.ToString(),
            details.PrefilledSlots,
            (details.ConfirmedParticipants ?? [])
                .Select(p => new MatchConfirmedParticipantResponse(p.PhotoUrl, p.IsMe))
                .ToList());
    }

    /// <summary>
    /// O binding de <c>string?</c> transforma <c>?occurrenceId=</c> em <c>null</c>;
    /// parâmetro presente mas vazio é inválido (404), não "ausente" (spec 0013, A9).
    /// </summary>
    private string? RequestedOccurrenceId(string? bound) =>
        Request.Query.ContainsKey("occurrenceId") ? bound ?? string.Empty : null;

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

    /// <summary>409 "capacity-below-confirmed" (R13) — a capacidade nova ficaria abaixo das reservas confirmadas.</summary>
    private ObjectResult CapacityBelowConfirmedProblem(int? minimumCapacity = null) => Problem(
        type: "https://fecha11.app/errors/capacity-below-confirmed",
        title: "Capacidade abaixo dos confirmados",
        detail: minimumCapacity is { } minimum
            ? $"A capacidade não pode ficar abaixo do número de jogadores já confirmados. O mínimo agora é {minimum}."
            : "A capacidade não pode ficar abaixo do número de jogadores já confirmados.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "prefilled-slots-exceed-capacity" (spec 0033, R7) — com a extensão <c>maxPrefilledSlots</c>.</summary>
    private ObjectResult PrefilledSlotsExceedCapacityProblem(int maxPrefilledSlots)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext,
            statusCode: StatusCodes.Status409Conflict,
            title: "Vagas já preenchidas acima do permitido",
            type: "https://fecha11.app/errors/prefilled-slots-exceed-capacity",
            detail: $"Com as reservas confirmadas e a capacidade desta data, o máximo de vagas já preenchidas (incluindo você) é {maxPrefilledSlots}.");
        problem.Extensions["maxPrefilledSlots"] = maxPrefilledSlots;

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict };
    }

    /// <summary>409 "match-frozen" (R13) — com confirmados além do organizador, só descrição, instruções adicionais e capacidade mudam.</summary>
    private ObjectResult MatchFrozenProblem() => Problem(
        type: "https://fecha11.app/errors/match-frozen",
        title: "Partida com jogadores confirmados",
        detail: "Com jogadores confirmados, só a descrição, as instruções adicionais e a capacidade podem ser alteradas.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>410 "match-cancelled" (R6, spec 0009) — mesmo tipo do <c>409</c> de edição, mas na leitura a partida cancelada é "gone".</summary>
    private ObjectResult MatchCancelledGoneProblem() => Problem(
        type: "https://fecha11.app/errors/match-cancelled",
        title: "Partida cancelada",
        detail: "Esta partida foi cancelada.",
        statusCode: StatusCodes.Status410Gone);

    /// <summary>409 "series-scope-required" (spec 0014) — com mais de uma ocorrência, editar/cancelar exige escolher uma data ou a série.</summary>
    private ObjectResult SeriesScopeRequiredProblem(string action) => Problem(
        type: "https://fecha11.app/errors/series-scope-required",
        title: "Escolha o escopo",
        detail: $"Escolha uma data ou a série inteira para {action}.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "occurrence-cancelled" (spec 0014) — não é possível editar uma data já cancelada.</summary>
    private ObjectResult OccurrenceCancelledProblem() => Problem(
        type: "https://fecha11.app/errors/occurrence-cancelled",
        title: "Data cancelada",
        detail: "Não é possível editar uma data cancelada.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "no-future-occurrences" (spec 0014) — a série não tem nenhuma data futura ativa para editar.</summary>
    private ObjectResult NoFutureOccurrencesProblem() => Problem(
        type: "https://fecha11.app/errors/no-future-occurrences",
        title: "Sem datas futuras",
        detail: "A série não tem nenhuma data futura ativa para editar.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "concurrent-modification" (spec 0014) — o endereço mudou entre a geocodificação e a gravação; repetir a edição.</summary>
    private ObjectResult ConcurrentModificationProblem() => Problem(
        type: "https://fecha11.app/errors/concurrent-modification",
        title: "Partida alterada por outra requisição",
        detail: "A partida foi alterada por outra requisição. Tente novamente.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "match-frozen" da série (spec 0014, opção A) — com a extensão <c>blockingOccurrences</c> das datas que bloqueiam.</summary>
    private ObjectResult SeriesMatchFrozenProblem(IReadOnlyList<OccurrenceRef> blockingOccurrences)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(
            HttpContext,
            statusCode: StatusCodes.Status409Conflict,
            title: "Série com jogadores confirmados",
            type: "https://fecha11.app/errors/match-frozen",
            detail: "Com jogadores confirmados em alguma data futura, só a descrição e as instruções adicionais podem ser alteradas na série.");
        problem.Extensions["blockingOccurrences"] = blockingOccurrences;

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict };
    }

    /// <summary>409 "occurrence-already-started" (R8) — não é possível editar uma partida cuja ocorrência já começou/passou.</summary>
    private ObjectResult OccurrenceAlreadyStartedProblem() => Problem(
        type: "https://fecha11.app/errors/occurrence-already-started",
        title: "Ocorrência já iniciada",
        detail: "Não é possível editar uma partida cuja ocorrência já começou.",
        statusCode: StatusCodes.Status409Conflict);
}

/// <summary>
/// Campos editáveis de uma partida: corpo de <c>PATCH /api/v1/matches/{id}</c>
/// (plano 0006, "Semântica do PATCH") e base de <see cref="CreateMatchRequest"/>. Campos obrigatórios marcados com
/// <c>required</c> (C#): a ausência no JSON vira <c>JsonException</c> na
/// desserialização, que o <c>[ApiController]</c> converte automaticamente em
/// <c>400 ValidationProblemDetails</c> — mesmo mecanismo vale para os dois
/// verbos. <c>ApprovalMode</c> chega como <c>string</c> (não o enum
/// diretamente) para não admitir um default silencioso (R6) — validado em
/// <see cref="MatchFieldValidation"/>, compartilhado por
/// <see cref="CreateMatchUseCase"/> e <see cref="UpdateMatchUseCase"/>.
/// </summary>
public record MatchFieldsRequest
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
/// Corpo de <c>POST /api/v1/matches</c>: os campos da partida mais a
/// recorrência opcional (spec 0013). <c>RecurrenceType</c> ausente vale
/// <c>Single</c>; chega como <c>string</c> (validado em
/// <see cref="RecurrenceValidation"/>, sem texto numérico). <c>RecurrenceEndDate</c>
/// é uma data local <c>yyyy-MM-dd</c> inclusiva; <c>RecurrenceCount</c> inclui a
/// primeira ocorrência. Numa série, exatamente um dos dois limites.
/// </summary>
public sealed record CreateMatchRequest : MatchFieldsRequest
{
    public string? RecurrenceType { get; init; }

    public string? RecurrenceEndDate { get; init; }

    public int? RecurrenceCount { get; init; }

    /// <summary>Spec 0033: vagas já preenchidas ao criar, incluindo o organizador (1..capacidade); ausente = só o organizador.</summary>
    public int? PrefilledSlots { get; init; }
}

/// <summary>
/// Corpo de sucesso de <c>POST /api/v1/matches</c> (201) e de
/// <c>PATCH /api/v1/matches/{id}</c> (200). Os campos de data/capacidade são da
/// primeira ocorrência; <c>Occurrences</c> traz todas, ordenadas por
/// <c>StartsAt</c>. <c>CoverImageUrl</c> é a constante de fallback (R7) —
/// nunca uma coluna persistida.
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
    string CoverImageUrl,
    int OccurrenceCount,
    IReadOnlyList<MatchOccurrenceResponse> Occurrences,
    string ShareCode);

/// <summary>Uma ocorrência da série em <see cref="MatchResponse"/>.</summary>
public sealed record MatchOccurrenceResponse(Guid OccurrenceId, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>
/// Corpo de sucesso de <c>POST /api/v1/matches/{id}/cancel</c> (200, R9) —
/// <see cref="Status"/>/<see cref="OccurrenceStatus"/> sempre
/// <c>"Cancelled"</c> numa resposta de sucesso (idempotente).
/// </summary>
public sealed record MatchCancelResponse(Guid Id, string Status, string OccurrenceStatus);

/// <summary>Corpo de <c>200</c> de <c>POST /api/v1/matches/{id}/share-code/regenerate</c> (spec 0038, R18).</summary>
public sealed record RegenerateShareCodeResponse(string ShareCode);

/// <summary>Corpo de <c>PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}</c> (spec 0014): os quatro campos próprios da ocorrência, obrigatórios, mais <c>prefilledSlots</c> opcional (spec 0033).</summary>
public sealed record UpdateOccurrenceRequest
{
    public required DateTimeOffset StartsAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    public required int TotalCapacity { get; init; }

    public required int MinimumPlayers { get; init; }

    /// <summary>Spec 0033 (R7): opcional; total já preenchido incluindo o organizador. Ausente mantém o valor atual.</summary>
    public int? PrefilledSlots { get; init; }
}

/// <summary>Uma ocorrência na resposta da edição de uma data (spec 0014).</summary>
public sealed record OccurrenceResponse(
    Guid OccurrenceId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalCapacity,
    int MinimumPlayers,
    int ConfirmedCount,
    string Status,
    int? PrefilledSlots = null);

/// <summary>Corpo de sucesso de <c>PATCH /api/v1/matches/{id}/occurrences/{occurrenceId}</c> (200).</summary>
public sealed record OccurrenceUpdateResponse(Guid MatchId, OccurrenceResponse Occurrence);

/// <summary>Corpo de sucesso de <c>POST /api/v1/matches/{id}/occurrences/{occurrenceId}/cancel</c> (200, idempotente).</summary>
public sealed record OccurrenceCancelResponse(Guid MatchId, string MatchStatus, Guid OccurrenceId, string OccurrenceStatus);

/// <summary>
/// Corpo de <c>PATCH /api/v1/matches/{id}/series</c> (spec 0014): campos da
/// partida e do endereço (substituição completa, todos obrigatórios) e campos de
/// ocorrência opcionais; <c>StartTime</c> (<c>HH:mm</c>) e <c>DurationMinutes</c>
/// vêm juntos ou nenhum.
/// </summary>
public sealed record UpdateSeriesRequest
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

    public required string AddressStreet { get; init; }

    public required string AddressNeighborhood { get; init; }

    public required string AddressCity { get; init; }

    public required string AddressState { get; init; }

    public required string AddressZipCode { get; init; }

    public string? StartTime { get; init; }

    public int? DurationMinutes { get; init; }

    public int? TotalCapacity { get; init; }

    public int? MinimumPlayers { get; init; }
}

/// <summary>Campos da partida na resposta de <c>PATCH /api/v1/matches/{id}/series</c>.</summary>
public sealed record SeriesMatchResponse(
    Guid MatchId,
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
    string AddressStreet,
    string AddressNeighborhood,
    string AddressCity,
    string AddressState,
    string AddressZipCode);

/// <summary>Corpo de sucesso de <c>PATCH /api/v1/matches/{id}/series</c> (200); com <c>DryRun</c> nada foi persistido.</summary>
public sealed record SeriesUpdateResponse(
    bool DryRun,
    SeriesMatchResponse Match,
    IReadOnlyList<SeriesOccurrenceResult> Results);

/// <summary>Corpo de sucesso de <c>POST /api/v1/matches/{id}/series/cancel</c> (200, idempotente); com <c>DryRun</c> nada foi persistido.</summary>
public sealed record SeriesCancelResponse(bool DryRun, string MatchStatus, IReadOnlyList<OccurrenceRef> Cancelled);

/// <summary>Corpo de <c>POST /api/v1/matches/search-location</c> (R2, spec 0008 — fatia 1b) — endereço de texto livre a geocodificar.</summary>
public sealed record SearchLocationRequest(string Address);

/// <summary>Corpo de sucesso de <c>POST /api/v1/matches/search-location</c> (200) — coordenada resolvida, para o front usar como referência de raio/distância na busca seguinte.</summary>
public sealed record SearchLocationResponse(double Latitude, double Longitude);

/// <summary>Corpo de sucesso de <c>GET /api/v1/matches</c> (200, R1–R5, spec 0007) — página de ocorrências futuras/ativas, ordenadas por data crescente.</summary>
public sealed record ListMatchesResponse(
    IReadOnlyList<MatchListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasNextPage);

/// <summary>
/// Corpo de sucesso de <c>GET /api/v1/matches/{id}</c> (200, R1–R3, spec 0009).
/// Sem coordenadas, <c>OrganizerId</c> ou e-mail por construção (o tipo não
/// tem esses campos); rua e CEP só em <paramref name="Address"/>.
/// </summary>
/// <param name="AvailableSlots">Vagas reais: <c>TotalCapacity - ConfirmedCount</c> (reservas pendentes não consomem vaga).</param>
/// <param name="ConfirmedCount">Reservas confirmadas na ocorrência (só a contagem; sem nomes).</param>
/// <param name="MyReservationStatus"><c>Pending</c>, <c>Confirmed</c> ou <c>Waitlisted</c> da reserva vigente do usuário autenticado; <c>null</c> sem ela.</param>
/// <param name="MyReservationId">Id da reserva vigente do usuário autenticado (inclusive <c>Waitlisted</c>); <c>null</c> sem ela.</param>
/// <param name="IsOrganizer">O usuário autenticado é o organizador (só o booleano; o id nunca é serializado).</param>
/// <param name="MyPaymentStatus"><c>Pending</c> ou <c>Paid</c> (spec 0028): só para o dono de reserva <c>Confirmed</c> em partida paga; <c>null</c> para os demais (organizador e partida gratuita inclusos).</param>
/// <param name="MyLastOutcome"><c>Rejected</c> ou <c>Removed</c> quando a reserva mais recente do usuário terminou assim e não há reserva ativa; <c>null</c> caso contrário (inclui <c>Cancelled</c>).</param>
/// <param name="Address">Rua e CEP só para o dono de reserva <c>Confirmed</c> (organizador sempre); <c>null</c> para os demais, inclusive <c>Waitlisted</c>.</param>
/// <param name="OrganizerDisplayName">Nome de exibição do organizador (ex. "Rafa M."), ou "Organizador" quando não resolvido.</param>
/// <param name="DistanceKm">Distância em km, 1 casa decimal — <c>null</c> sem localização de referência válida.</param>
/// <param name="OccurrenceCount">Total de ocorrências da partida (1 na partida única).</param>
/// <param name="Occurrences">Todas as ocorrências, ordenadas por <c>StartsAt</c>, sem dados de terceiros.</param>
/// <param name="ConfirmedParticipants">Escalação com fotos da ocorrência exibida (spec 0034): só quem tem foto ou é o próprio usuário, máx. 10, ordem sem relação com a de entrada; sem nome nem id.</param>
/// <param name="OccurrenceStatus">Status da ocorrência exibida (<c>Active</c> ou <c>Cancelled</c>).</param>
/// <param name="ShareCode">Código do link curto (spec 0038); só nesta resposta autenticada, nunca em rota anônima.</param>
public sealed record MatchDetailsResponse(
    Guid MatchId,
    Guid OccurrenceId,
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
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalCapacity,
    int MinimumPlayers,
    int AvailableSlots,
    int ConfirmedCount,
    string? MyReservationStatus,
    Guid? MyReservationId,
    bool IsOrganizer,
    string? MyLastOutcome,
    string OrganizerDisplayName,
    string Neighborhood,
    string City,
    string State,
    MatchAddressResponse? Address,
    double? DistanceKm,
    string CoverImageUrl,
    int OccurrenceCount,
    IReadOnlyList<MatchDetailsOccurrenceResponse> Occurrences,
    string OccurrenceStatus,
    string ShareCode,
    string CoverImageSource,
    bool PlaceImageUsed,
    OrganizerRatingResponse? OrganizerRating,
    string? MyPaymentStatus,
    int? PrefilledSlots = null,
    IReadOnlyList<MatchConfirmedParticipantResponse>? ConfirmedParticipants = null);

/// <summary>
/// Confirmado na escalação (spec 0034, R10): só <c>PhotoUrl</c> (chave sem id; <c>null</c> para o próprio
/// usuário sem foto) e <c>IsMe</c>. Nunca nome, id nem e-mail.
/// </summary>
public sealed record MatchConfirmedParticipantResponse(string? PhotoUrl, bool IsMe);

/// <summary>Nota média agregada do organizador (spec 0021): 1 casa decimal e quantidade de avaliações; nunca o id nem comentários.</summary>
public sealed record OrganizerRatingResponse(decimal Average, int Count);

/// <summary>Uma data da partida em <see cref="MatchDetailsResponse"/> (spec 0013); <c>Status</c> é <c>Active</c> ou <c>Cancelled</c>.</summary>
public sealed record MatchDetailsOccurrenceResponse(Guid OccurrenceId, DateTimeOffset StartsAt, string Status, int AvailableSlots, int? PrefilledSlots = null);

/// <summary>Endereço completo de <see cref="MatchDetailsResponse"/> — sem coordenadas.</summary>
public sealed record MatchAddressResponse(string Street, string ZipCode);

/// <summary>
/// Corpo de sucesso de <c>GET /api/v1/matches/{id}/preview</c> (200, R7, spec
/// 0009) — anônimo, só os 4 campos das meta tags Open Graph.
/// </summary>
public sealed record MatchPreviewResponse(
    string Name,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string CoverImageUrl);

/// <summary>
/// Corpo de sucesso de <c>GET /api/v1/matches/share/{code}</c> (200, spec 0038, R3) — anônimo,
/// exatamente estas chaves: nunca descrição, rua, número, CEP, coordenadas, organizador
/// (id ou nome), participantes, contagens de confirmados/externas, vagas pré-preenchidas nem código.
/// <c>OccurrenceStatus</c> é <c>Active</c> ou <c>Cancelled</c>.
/// </summary>
public sealed record SharedMatchResponse(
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
    string CoverImageUrl,
    OrganizerRatingResponse? OrganizerRating,
    string Neighborhood,
    string City,
    string State,
    string OccurrenceStatus,
    Guid? NextOccurrenceId);

/// <summary>
/// Corpo de sucesso de <c>GET /api/v1/matches</c> para o visitante anônimo (R2, spec 0031):
/// mesma paginação, itens sem coordenadas. Tipo próprio (sem herança) para que o contrato
/// do usuário logado (<see cref="ListMatchesResponse"/>) não mude.
/// </summary>
public sealed record PublicListMatchesResponse(
    IReadOnlyList<PublicMatchListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasNextPage);

/// <summary>
/// Item anônimo da listagem (R2, spec 0031): as chaves de <see cref="MatchListItemResponse"/>
/// menos <c>Latitude</c>/<c>Longitude</c> (nem a aproximação de 2 casas sai para anônimos);
/// <c>FromMyGroups</c> é sempre <c>false</c>.
/// </summary>
public sealed record PublicMatchListItemResponse(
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
    string CoverImageUrl,
    double? DistanceKm,
    OrganizerRatingResponse? OrganizerRating,
    bool FromMyGroups,
    bool IsFeatured);

/// <summary>Um item da listagem (R4) — card de partida.</summary>
/// <param name="DistanceKm">Distância até a localização de referência, em km, com 1 casa decimal (R4, spec 0008; arredondada na spec 0016) — <c>null</c> sem localização conhecida (R13).</param>
/// <param name="Latitude">Latitude **aproximada** (2 casas decimais, ≈ 1,1 km) do local da partida, só para o pin do mapa (spec 0016, ADR 0022). Nunca a coordenada armazenada.</param>
/// <param name="Longitude">Longitude aproximada, mesma regra de <paramref name="Latitude"/>.</param>
/// <param name="FromMyGroups"><c>true</c> quando o organizador divide um grupo com o usuário autenticado (spec 0025); só o booleano, nunca o id do organizador.</param>
/// <param name="IsFeatured"><c>true</c> quando o organizador tem assinatura vigente (spec 0029): vem primeiro dentro da ordenação e leva o selo "Destaque"; sempre <c>false</c> com a cobrança desligada.</param>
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
    string CoverImageUrl,
    double? DistanceKm,
    double Latitude,
    double Longitude,
    OrganizerRatingResponse? OrganizerRating,
    bool FromMyGroups,
    bool IsFeatured);

/// <summary>Limites do upload de capa (spec 0015, D3).</summary>
/// <summary>
/// Impede o MVC de ler o formulário durante o model binding: a leitura é feita sob demanda
/// no caso de uso (depois de 404/403/409), então 413 e 400 saem com os códigos do domínio
/// em vez do 400 genérico de validação.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableFormValueModelBindingAttribute : Attribute, IResourceFilter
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

public sealed record SelectPlaceImageRequest(string? SelectionToken);

public sealed record PlaceAttributionResponse(string DisplayName, string? Uri);

public sealed record PlaceLookupResponse(string PhotoUri, IReadOnlyList<PlaceAttributionResponse> Attributions, string SelectionToken);

public sealed record PlaceImageResponse(string PhotoUri, IReadOnlyList<PlaceAttributionResponse> Attributions);

public static class MatchImageRequestLimits
{
    /// <summary>Arquivo: 5 MB.</summary>
    public const int MaxFileBytes = Fecha11.Shared.Contracts.Media.ImageLimits.MaxBytes;

    /// <summary>Corpo inteiro (arquivo + envelope multipart): 5,5 MB.</summary>
    public const int MaxRequestBytes = MaxFileBytes + 512 * 1024;
}

/// <summary>Corpo de sucesso do upload de capa (200).</summary>
/// <param name="CoverImageUrl">URL da capa nova (storage público).</param>
/// <param name="CoverImageSource">Origem da capa (<c>Upload</c>).</param>
public sealed record MatchCoverResponse(string CoverImageUrl, string CoverImageSource);

