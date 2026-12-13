using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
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
    CapacityBelowConfirmed,
    MatchFrozen,
    SeriesScopeRequired,
    ConcurrentModification,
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

    public static UpdateMatchResult CapacityBelowConfirmed() =>
        new(UpdateMatchOutcome.CapacityBelowConfirmed, null, null, null, []);

    public static UpdateMatchResult MatchFrozen() =>
        new(UpdateMatchOutcome.MatchFrozen, null, null, null, []);

    public static UpdateMatchResult SeriesScopeRequired() =>
        new(UpdateMatchOutcome.SeriesScopeRequired, null, null, null, []);

    public static UpdateMatchResult ConcurrentModification() =>
        new(UpdateMatchOutcome.ConcurrentModification, null, null, null, []);
}

/// <summary>
/// Caso de uso de edição de partida (R8, R10, R11 — spec 0006, fatia 2; R13 —
/// spec 0010). Ordem das checagens (plano, "Ordem das checagens em
/// PATCH/cancel"): <c>404</c> (partida não existe) → <c>403</c> (chamador não é
/// o organizador, R10) → <c>409</c> <c>series-scope-required</c> (spec 0014: mais
/// de uma ocorrência) → <c>409</c> (<c>match-cancelled</c>/
/// <c>occurrence-already-started</c>) → <c>400</c> (validações de negócio —
/// campo obrigatório ausente já é <c>400</c> antes disso, no model binding) →
/// <c>409</c> da spec 0010 (R13: <c>capacity-below-confirmed</c> primeiro,
/// depois <c>match-frozen</c>). Revalida tudo que <see cref="CreateMatchUseCase"/>
/// valida (mesmo <see cref="MatchFieldValidation"/>), via
/// <see cref="TimeProvider.GetUtcNow"/> no momento da edição, não da criação.
/// Só chama <see cref="IAddressGeocoder"/> de novo se os campos de endereço
/// mudaram em relação ao <see cref="MatchLocation"/> já persistido (economiza
/// cota da API numa edição que não mexeu no endereço).
///
/// Concorrência com reservas (spec 0010, D7): a leitura inicial é
/// <c>AsNoTracking</c> e a geocodificação (chamada externa) acontece
/// <b>antes</b> de qualquer trava. Depois, dentro de uma transação, a trava da
/// ocorrência (<see cref="IOccurrenceSeatGate.LockOccurrenceAsync"/>) é a
/// primeira operação e só então as entidades são carregadas com tracking:
/// cancelamento/início, <c>ConfirmedCount</c> e a existência de confirmado além
/// do organizador são lidos sob a trava, então nenhuma reserva confirma entre
/// a checagem e o <c>SaveChanges</c>. O <c>CHECK</c> do banco é a última
/// barreira (uma violação, que não deve ocorrer com a trava, vira 500).
/// Transação via <c>BeginTransactionAsync</c> direto: o host não usa
/// <c>EnableRetryOnFailure</c> (se ligar, a unidade vai dentro de
/// <c>CreateExecutionStrategy().ExecuteAsync</c>, limpando o ChangeTracker).
/// </summary>
public sealed class UpdateMatchUseCase(
    DbContext dbContext,
    IAddressGeocoder addressGeocoder,
    IOccurrenceSeatGate occurrenceSeatGate,
    IReservationStatusLookup reservationStatusLookup,
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public async Task<UpdateMatchResult> ExecuteAsync(UpdateMatchInput input, CancellationToken cancellationToken)
    {
        // Leitura inicial sem tracking: nada é rastreado antes da trava.
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return UpdateMatchResult.NotFound();
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return UpdateMatchResult.Forbidden();
        }

        // Spec 0014: com mais de uma ocorrência o escopo (data ou série) é
        // explícito; checado antes de validação, consultas de referência e geocoder.
        if (await MatchSeriesGuard.HasMultipleOccurrencesAsync(dbContext, input.MatchId, cancellationToken))
        {
            return UpdateMatchResult.SeriesScopeRequired();
        }

        var currentOccurrence = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.MatchId == input.MatchId, cancellationToken);
        var currentLocation = await dbContext.Set<MatchLocation>()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == input.MatchId, cancellationToken);

        // Ocorrência/localização são gravadas na mesma SaveChangesAsync da
        // criação — nunca deveriam faltar para uma Match existente, mas
        // tratamos defensivamente como 404 em vez de deixar um
        // NullReferenceException escapar.
        if (currentOccurrence is null || currentLocation is null)
        {
            return UpdateMatchResult.NotFound();
        }

        if (currentMatch.Status == MatchStatus.Cancelled)
        {
            return UpdateMatchResult.MatchCancelled();
        }

        if (currentOccurrence.StartsAt <= timeProvider.GetUtcNow())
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
        // persistido (plano, "Semântica do PATCH"). Geocodifica antes da
        // trava (D7): chamada externa nunca fica dentro da transação.
        Point? newCoordinates = null;

        if (AddressDiffers(currentLocation, input, normalizedState))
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
            newCoordinates = new Point(x: geocodingResult.Longitude, y: geocodingResult.Latitude) { SRID = 4326 };
        }

        // Já validado por MatchFieldValidation.Validate — seguro usar
        // Enum.Parse direto aqui.
        var approvalMode = Enum.Parse<MatchApprovalMode>(input.ApprovalMode, ignoreCase: true);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Primeiro passo na transação: a trava. Só depois disso o primeiro
        // carregamento com tracking.
        if (await occurrenceSeatGate.LockOccurrenceAsync(input.MatchId, currentOccurrence.Id, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.NotFound();
        }

        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        var occurrence = await dbContext.Set<MatchOccurrence>().FirstOrDefaultAsync(o => o.Id == currentOccurrence.Id, cancellationToken);
        var location = await dbContext.Set<MatchLocation>().FirstOrDefaultAsync(l => l.Id == input.MatchId, cancellationToken);

        if (match is null || occurrence is null || location is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.NotFound();
        }

        // Revalida sob a trava: cancelamento/início podem ter ocorrido
        // depois da leitura inicial.
        if (match.Status == MatchStatus.Cancelled)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.MatchCancelled();
        }

        if (occurrence.StartsAt <= timeProvider.GetUtcNow())
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.OccurrenceAlreadyStarted();
        }

        // R13 — capacidade nunca abaixo de ConfirmedCount + ExternalConfirmedCount (spec 0033, R8;
        // checada antes do congelamento). Nenhum dos dois muda aqui.
        if (input.TotalCapacity < occurrence.ConfirmedCount + occurrence.ExternalConfirmedCount)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.CapacityBelowConfirmed();
        }

        // R13 — com confirmado além do organizador, só descrição, instruções
        // adicionais e capacidade mudam; o resto congela.
        if (await reservationStatusLookup.HasConfirmedOtherThanAsync(occurrence.Id, match.OrganizerId, cancellationToken)
            && ChangesFrozenFields(match, occurrence, location, input, approvalMode, normalizedState))
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateMatchResult.MatchFrozen();
        }

        // Endereço e coordenadas são gravados sempre como par: se o endereço
        // persistido mudou desde a pré-checagem (ex.: PATCH /series concorrente),
        // não há coordenadas para o endereço do corpo.
        if (AddressDiffers(location, input, normalizedState))
        {
            if (newCoordinates is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return UpdateMatchResult.ConcurrentModification();
            }

            location.Coordinates = newCoordinates;
        }

        var textChanged = MatchChangeDetection.FreeTextDiffers(match.Description, input.Description)
            || MatchChangeDetection.FreeTextDiffers(match.AdditionalInstructions, input.AdditionalInstructions);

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

        // Spec 0018 R5: só descrição/instruções notificam (capacidade é ruído), na
        // mesma transação e com os destinatários lidos sob a trava.
        if (textChanged)
        {
            await MatchNotifications.PublishAsync(
                recipientsLookup,
                notificationPublisher,
                NotificationTypes.MatchUpdated,
                match.OrganizerId,
                match.Id,
                [occurrence.Id],
                MatchNotifications.ConfirmedOnly,
                includeCount: false,
                cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return UpdateMatchResult.Updated(match, occurrence, location);
    }

    private static bool AddressDiffers(MatchLocation location, UpdateMatchInput input, string normalizedState) =>
        MatchChangeDetection.AddressDiffers(
            location,
            input.AddressStreet,
            input.AddressNeighborhood,
            input.AddressCity,
            normalizedState,
            input.AddressZipCode);

    /// <summary>
    /// Compara cada campo congelável com o valor persistido (ver
    /// <see cref="MatchChangeDetection"/>) e, além dos campos do
    /// <see cref="Match"/>, início, fim e mínimo de jogadores da ocorrência.
    /// </summary>
    private static bool ChangesFrozenFields(
        Match match,
        MatchOccurrence occurrence,
        MatchLocation location,
        UpdateMatchInput input,
        MatchApprovalMode approvalMode,
        string normalizedState) =>
        MatchChangeDetection.FrozenMatchFieldsDiffer(
            match,
            input.Name,
            input.SportCategoryId,
            input.CompetitionLevelId,
            input.MinAge,
            input.MaxAge,
            input.IsFree,
            input.PricePerParticipant,
            approvalMode)
        || occurrence.StartsAt != input.StartsAt.ToUniversalTime()
        || occurrence.EndsAt != input.EndsAt.ToUniversalTime()
        || occurrence.MinimumPlayers != input.MinimumPlayers
        || AddressDiffers(location, input, normalizedState);
}
