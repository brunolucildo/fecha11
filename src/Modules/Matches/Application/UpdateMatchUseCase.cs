using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="UpdateMatchUseCase"/> (R8, R10, R11 — spec 0006, fatia 2).</summary>
public enum UpdateMatchOutcome
{
    Updated,
    NotFound,
    Forbidden,
    MatchCancelled,
    OccurrenceAlreadyStarted,
    ValidationFailed,
    InvalidSportCategory,
    InvalidCompetitionLevel,
    AddressNotGeocoded,
}

/// <summary>
/// Dados de entrada de <see cref="UpdateMatchUseCase.ExecuteAsync"/> — mesmo
/// conjunto de campos editáveis de <see cref="CreateMatchInput"/> (plano,
/// "Semântica do PATCH": o corpo precisa conter todo o conjunto, nunca um
/// merge-patch), mais o <c>MatchId</c> da rota e o <c>OrganizerId</c> do
/// claim do JWT (nunca do body, R10).
/// </summary>
public sealed record UpdateMatchInput(
    Guid MatchId,
    Guid OrganizerId,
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
    string AddressStreet,
    string AddressNeighborhood,
    string AddressCity,
    string AddressState,
    string AddressZipCode);

/// <summary>
/// Resultado de <see cref="UpdateMatchUseCase.ExecuteAsync"/> — carrega só os
/// dados relevantes para o <c>Outcome</c> (controller traduz em
/// <c>IActionResult</c>/Problem Details, nunca decide regra de negócio).
/// </summary>
public sealed class UpdateMatchResult
{
    private UpdateMatchResult(
        UpdateMatchOutcome outcome,
        Match? match,
        MatchOccurrence? occurrence,
        MatchLocation? location,
        IReadOnlyList<MatchValidationError> errors)
    {
        Outcome = outcome;
        Match = match;
        Occurrence = occurrence;
        Location = location;
        Errors = errors;
    }

    public UpdateMatchOutcome Outcome { get; }

    public Match? Match { get; }

    public MatchOccurrence? Occurrence { get; }

    public MatchLocation? Location { get; }

    public IReadOnlyList<MatchValidationError> Errors { get; }

    public static UpdateMatchResult Updated(Match match, MatchOccurrence occurrence, MatchLocation location) =>
        new(UpdateMatchOutcome.Updated, match, occurrence, location, []);

    public static UpdateMatchResult NotFound() => new(UpdateMatchOutcome.NotFound, null, null, null, []);

    public static UpdateMatchResult Forbidden() => new(UpdateMatchOutcome.Forbidden, null, null, null, []);

    public static UpdateMatchResult MatchCancelled() => new(UpdateMatchOutcome.MatchCancelled, null, null, null, []);

    public static UpdateMatchResult OccurrenceAlreadyStarted() => new(UpdateMatchOutcome.OccurrenceAlreadyStarted, null, null, null, []);

    public static UpdateMatchResult ValidationFailed(IReadOnlyList<MatchValidationError> errors) =>
        new(UpdateMatchOutcome.ValidationFailed, null, null, null, errors);

    public static UpdateMatchResult InvalidSportCategory() =>
        new(UpdateMatchOutcome.InvalidSportCategory, null, null, null, []);

    public static UpdateMatchResult InvalidCompetitionLevel() =>
        new(UpdateMatchOutcome.InvalidCompetitionLevel, null, null, null, []);

    public static UpdateMatchResult AddressNotGeocoded() =>
        new(UpdateMatchOutcome.AddressNotGeocoded, null, null, null, []);
}

/// <summary>
/// Caso de uso de edição de partida (R8, R10, R11 — spec 0006, fatia 2).
/// Ordem das checagens (plano, "Ordem das checagens em PATCH/cancel"):
/// <c>404</c> (partida não existe) → <c>403</c> (chamador não é o
/// organizador, R10) → <c>409</c> (<c>match-cancelled</c>/
/// <c>occurrence-already-started</c>) → <c>400</c> (validações de negócio —
/// campo obrigatório ausente já é <c>400</c> antes disso, no model
/// binding). Revalida tudo que <see cref="CreateMatchUseCase"/> valida
/// (mesmo <see cref="MatchFieldValidation"/>), via <see cref="TimeProvider.GetUtcNow"/>
/// no momento da edição, não da criação. Só chama
/// <see cref="IAddressGeocoder"/> de novo se os campos de endereço mudaram em
/// relação ao <see cref="MatchLocation"/> já persistido (economiza cota da
/// API numa edição que não mexeu no endereço).
/// </summary>
public sealed class UpdateMatchUseCase(
    DbContext dbContext,
    IAddressGeocoder addressGeocoder,
    TimeProvider timeProvider)
{
    public async Task<UpdateMatchResult> ExecuteAsync(UpdateMatchInput input, CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (match is null)
        {
            return UpdateMatchResult.NotFound();
        }

        if (match.OrganizerId != input.OrganizerId)
        {
            return UpdateMatchResult.Forbidden();
        }

        var occurrence = await dbContext.Set<MatchOccurrence>()
            .FirstOrDefaultAsync(o => o.MatchId == input.MatchId, cancellationToken);
        var location = await dbContext.Set<MatchLocation>()
            .FirstOrDefaultAsync(l => l.Id == input.MatchId, cancellationToken);

        // Ocorrência/localização são gravadas na mesma SaveChangesAsync da
        // criação — nunca deveriam faltar para uma Match existente, mas
        // tratamos defensivamente como 404 em vez de deixar um
        // NullReferenceException escapar.
        if (occurrence is null || location is null)
        {
            return UpdateMatchResult.NotFound();
        }

        var now = timeProvider.GetUtcNow();

        if (match.Status == MatchStatus.Cancelled)
        {
            return UpdateMatchResult.MatchCancelled();
        }

        if (occurrence.StartsAt <= now)
        {
            return UpdateMatchResult.OccurrenceAlreadyStarted();
        }

        var errors = MatchFieldValidation.Validate(
            input.Name,
            input.MinAge,
            input.MaxAge,
            input.IsFree,
            input.PricePerParticipant,
            input.ApprovalMode,
            input.StartsAt,
            input.EndsAt,
            input.TotalCapacity,
            input.MinimumPlayers,
            input.AddressState,
            input.AddressZipCode,
            timeProvider);

        if (errors.Count > 0)
        {
            return UpdateMatchResult.ValidationFailed(errors);
        }

        if (!await MatchReferenceDataValidation.SportCategoryExistsAsync(dbContext, input.SportCategoryId, cancellationToken))
        {
            return UpdateMatchResult.InvalidSportCategory();
        }

        if (!await MatchReferenceDataValidation.CompetitionLevelExistsAsync(dbContext, input.CompetitionLevelId, cancellationToken))
        {
            return UpdateMatchResult.InvalidCompetitionLevel();
        }

        var normalizedState = input.AddressState.ToUpperInvariant();

        // Reenvio do endereço não gera nova chamada ao geocodificador se os
        // campos de endereço não mudaram em relação ao que já está
        // persistido (plano, "Semântica do PATCH").
        var addressChanged =
            !string.Equals(location.AddressStreet, input.AddressStreet, StringComparison.Ordinal)
            || !string.Equals(location.AddressNeighborhood, input.AddressNeighborhood, StringComparison.Ordinal)
            || !string.Equals(location.AddressCity, input.AddressCity, StringComparison.Ordinal)
            || !string.Equals(location.AddressState, normalizedState, StringComparison.Ordinal)
            || !string.Equals(location.AddressZipCode, input.AddressZipCode, StringComparison.Ordinal);

        if (addressChanged)
        {
            var geocodingResult = await addressGeocoder.GeocodeAsync(
                new GeocodingAddress(
                    input.AddressStreet,
                    input.AddressNeighborhood,
                    input.AddressCity,
                    input.AddressState,
                    input.AddressZipCode),
                cancellationToken);

            if (geocodingResult is null)
            {
                return UpdateMatchResult.AddressNotGeocoded();
            }

            // Point usa X = longitude, Y = latitude — ordem importa (mesma
            // nota de CreateMatchUseCase).
            location.Coordinates = new Point(x: geocodingResult.Longitude, y: geocodingResult.Latitude) { SRID = 4326 };
        }

        // Já validado por MatchFieldValidation.Validate — seguro usar
        // Enum.Parse direto aqui.
        var approvalMode = Enum.Parse<MatchApprovalMode>(input.ApprovalMode, ignoreCase: true);

        match.Name = input.Name.Trim();
        match.Description = input.Description;
        match.SportCategoryId = input.SportCategoryId;
        match.CompetitionLevelId = input.CompetitionLevelId;
        match.MinAge = input.MinAge;
        match.MaxAge = input.MaxAge;
        match.IsFree = input.IsFree;
        // R3: pricePerParticipant é ignorado e gravado como null quando a
        // partida é gratuita, mesmo que o request tenha enviado um valor.
        match.PricePerParticipant = input.IsFree ? null : input.PricePerParticipant;
        match.ApprovalMode = approvalMode;
        match.AdditionalInstructions = input.AdditionalInstructions;

        occurrence.StartsAt = input.StartsAt.ToUniversalTime();
        occurrence.EndsAt = input.EndsAt.ToUniversalTime();
        occurrence.TotalCapacity = input.TotalCapacity;
        occurrence.MinimumPlayers = input.MinimumPlayers;

        location.AddressStreet = input.AddressStreet;
        location.AddressNeighborhood = input.AddressNeighborhood;
        location.AddressCity = input.AddressCity;
        location.AddressState = normalizedState;
        location.AddressZipCode = input.AddressZipCode;

        await dbContext.SaveChangesAsync(cancellationToken);

        return UpdateMatchResult.Updated(match, occurrence, location);
    }
}
