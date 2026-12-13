using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="UpdateSeriesUseCase"/> (spec 0014, R2/R3/R4/R6).</summary>
public enum UpdateSeriesOutcome
{
    Updated,
    NotFound,
    Forbidden,
    ValidationFailed,
    InvalidSportCategory,
    InvalidCompetitionLevel,
    AddressNotGeocoded,
    MatchCancelled,
    NoFutureOccurrences,
    MatchFrozen,
    ConcurrentModification,
}

/// <summary>Ocorrência referenciada numa resposta (bloqueadora do congelamento ou cancelada).</summary>
public sealed record OccurrenceRef(Guid OccurrenceId, DateTimeOffset StartsAt);

/// <summary>Campos de ocorrência que ficaram de fora numa data, com o motivo.</summary>
public sealed record SkippedFields(IReadOnlyList<string> Fields, string Reason);

/// <summary>O que a edição da série fez numa ocorrência futura ativa.</summary>
public sealed record SeriesOccurrenceResult(
    Guid OccurrenceId,
    DateTimeOffset StartsAt,
    IReadOnlyList<string> AppliedFields,
    IReadOnlyList<SkippedFields> Skipped);

/// <summary>Motivos de <see cref="SkippedFields.Reason"/>.</summary>
public static class SeriesSkipReasons
{
    public const string HasConfirmedParticipants = "HasConfirmedParticipants";
    public const string CapacityBelowConfirmed = "CapacityBelowConfirmed";
    public const string WouldStartInPast = "WouldStartInPast";
    public const string MinimumAboveCapacity = "MinimumAboveCapacity";
}

/// <summary>
/// Entrada de <see cref="UpdateSeriesUseCase.ExecuteAsync"/>: substituição
/// completa dos campos do <see cref="Match"/> e do endereço, mais campos de
/// ocorrência opcionais; <c>OrganizerId</c> sempre do claim do JWT.
/// </summary>
public sealed record UpdateSeriesInput(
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
    string AddressStreet,
    string AddressNeighborhood,
    string AddressCity,
    string AddressState,
    string AddressZipCode,
    string? StartTime,
    int? DurationMinutes,
    int? TotalCapacity,
    int? MinimumPlayers,
    bool DryRun);

/// <summary>Resultado de <see cref="UpdateSeriesUseCase.ExecuteAsync"/>.</summary>
public sealed class UpdateSeriesResult
{
    private UpdateSeriesResult(
        UpdateSeriesOutcome outcome,
        bool dryRun,
        Match? match,
        MatchLocation? location,
        IReadOnlyList<SeriesOccurrenceResult> results,
        IReadOnlyList<OccurrenceRef> blockingOccurrences,
        IReadOnlyList<MatchValidationError> errors)
    {
        Outcome = outcome;
        DryRun = dryRun;
        Match = match;
        Location = location;
        Results = results;
        BlockingOccurrences = blockingOccurrences;
        Errors = errors;
    }

    public UpdateSeriesOutcome Outcome { get; }

    public bool DryRun { get; }

    public Match? Match { get; }

    public MatchLocation? Location { get; }

    public IReadOnlyList<SeriesOccurrenceResult> Results { get; }

    public IReadOnlyList<OccurrenceRef> BlockingOccurrences { get; }

    public IReadOnlyList<MatchValidationError> Errors { get; }

    public static UpdateSeriesResult Updated(
        bool dryRun,
        Match match,
        MatchLocation location,
        IReadOnlyList<SeriesOccurrenceResult> results) =>
        new(UpdateSeriesOutcome.Updated, dryRun, match, location, results, [], []);

    public static UpdateSeriesResult Failed(UpdateSeriesOutcome outcome) => new(outcome, false, null, null, [], [], []);

    public static UpdateSeriesResult Frozen(IReadOnlyList<OccurrenceRef> blockingOccurrences) =>
        new(UpdateSeriesOutcome.MatchFrozen, false, null, null, [], blockingOccurrences, []);

    public static UpdateSeriesResult ValidationFailed(IReadOnlyList<MatchValidationError> errors) =>
        new(UpdateSeriesOutcome.ValidationFailed, false, null, null, [], [], errors);
}

/// <summary>
/// Edição da série (spec 0014, R2/R3/R4/R6; opção A da pendência B1). Ordem:
/// <c>404</c> → <c>403</c> → <c>400</c> → pré-checagem sem trava (cancelada,
/// sem datas futuras, <c>match-frozen</c>) → geocodificação fora da transação
/// e da trava, só se o endereço mudou (nunca em <c>dryRun</c>) → transação com
/// <see cref="MatchOccurrenceLocking.LockMatchOccurrencesAsync"/> como primeiro
/// passo → <c>now</c> capturado uma vez → carga rastreada → revalidação.
/// Campo congelado do <see cref="Match"/> alterado com terceiro confirmado em
/// alguma data futura ativa recusa a operação inteira, sem aplicar nada. Datas
/// passadas ou canceladas nunca mudam (R4). Em cada data futura ativa, hora,
/// duração, mínimo e capacidade aplicam só quando permitido (R3); o que não
/// aplica volta em <c>skipped</c>, só se o valor mudaria. Um único
/// <c>SaveChanges</c>; <c>ConfirmedCount</c> nunca é tocado. <c>dryRun</c> roda
/// a mesma lógica e faz rollback.
/// </summary>
public sealed class UpdateSeriesUseCase(
    DbContext dbContext,
    IAddressGeocoder addressGeocoder,
    IReservationStatusLookup reservationStatusLookup,
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(-3);

    public async Task<UpdateSeriesResult> ExecuteAsync(UpdateSeriesInput input, CancellationToken cancellationToken)
    {
        var currentMatch = await dbContext.Set<Match>()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (currentMatch is null)
        {
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.NotFound);
        }

        if (currentMatch.OrganizerId != input.OrganizerId)
        {
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.Forbidden);
        }

        var errors = MatchFieldValidation.ValidateMatchFields(
            input.Name,
            input.MinAge,
            input.MaxAge,
            input.IsFree,
            input.PricePerParticipant,
            input.ApprovalMode,
            input.AddressState,
            input.AddressZipCode);
        errors.AddRange(MatchFieldValidation.ValidateSeriesOccurrenceFields(
            input.StartTime,
            input.DurationMinutes,
            input.TotalCapacity,
            input.MinimumPlayers,
            out var startTime));
        if (errors.Count > 0)
        {
            return UpdateSeriesResult.ValidationFailed(errors);
        }

        if (!await MatchReferenceDataValidation.SportCategoryExistsAsync(dbContext, input.SportCategoryId, cancellationToken))
        {
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.InvalidSportCategory);
        }

        if (!await MatchReferenceDataValidation.CompetitionLevelExistsAsync(dbContext, input.CompetitionLevelId, cancellationToken))
        {
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.InvalidCompetitionLevel);
        }

        var currentLocation = await dbContext.Set<MatchLocation>()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == input.MatchId, cancellationToken);
        if (currentLocation is null)
        {
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.NotFound);
        }

        var normalizedState = input.AddressState.ToUpperInvariant();
        var approvalMode = Enum.Parse<MatchApprovalMode>(input.ApprovalMode, ignoreCase: true);

        var currentOccurrences = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == input.MatchId)
            .ToListAsync(cancellationToken);
        var precheck = await EvaluateAsync(
            currentMatch,
            currentLocation,
            currentOccurrences,
            input,
            approvalMode,
            normalizedState,
            timeProvider.GetUtcNow(),
            cancellationToken);
        if (precheck.Rejection is not null)
        {
            return precheck.ToFailure();
        }

        Point? newCoordinates = null;

        if (!input.DryRun && MatchChangeDetection.AddressDiffers(
            currentLocation,
            input.AddressStreet,
            input.AddressNeighborhood,
            input.AddressCity,
            normalizedState,
            input.AddressZipCode))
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
                return UpdateSeriesResult.Failed(UpdateSeriesOutcome.AddressNotGeocoded);
            }

            // Point usa X = longitude, Y = latitude (mesma nota de CreateMatchUseCase).
            newCoordinates = new Point(x: geocodingResult.Longitude, y: geocodingResult.Latitude) { SRID = 4326 };
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var lockedIds = await dbContext.LockMatchOccurrencesAsync(input.MatchId, cancellationToken);
        if (lockedIds.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.NotFound);
        }

        var now = timeProvider.GetUtcNow();

        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        var location = await dbContext.Set<MatchLocation>().FirstOrDefaultAsync(l => l.Id == input.MatchId, cancellationToken);
        var occurrences = await dbContext.Set<MatchOccurrence>()
            .Where(o => o.MatchId == input.MatchId)
            .ToListAsync(cancellationToken);
        if (match is null || location is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.NotFound);
        }

        var evaluation = await EvaluateAsync(match, location, occurrences, input, approvalMode, normalizedState, now, cancellationToken);
        if (evaluation.Rejection is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return evaluation.ToFailure();
        }

        // Endereço e coordenadas só são gravados como par da mesma requisição: se o
        // endereço persistido mudou desde a pré-checagem, não há coordenadas para ele.
        var addressDiffers = MatchChangeDetection.AddressDiffers(
            location,
            input.AddressStreet,
            input.AddressNeighborhood,
            input.AddressCity,
            normalizedState,
            input.AddressZipCode);
        if (!input.DryRun && addressDiffers && newCoordinates is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return UpdateSeriesResult.Failed(UpdateSeriesOutcome.ConcurrentModification);
        }

        var textChanged = MatchChangeDetection.FreeTextDiffers(match.Description, input.Description)
            || MatchChangeDetection.FreeTextDiffers(match.AdditionalInstructions, input.AdditionalInstructions);

        ApplyMatchFields(match, location, input, approvalMode, normalizedState, newCoordinates);

        var results = evaluation.FutureOccurrences
            .Select(o => ApplyToOccurrence(o, evaluation.WithConfirmedOthers.Contains(o.Id), input, startTime, now))
            .ToList();

        if (input.DryRun)
        {
            await transaction.RollbackAsync(cancellationToken);
            // Descarta as alterações em memória do dryRun; o resultado (match,
            // location e results) já está materializado em objetos próprios.
            dbContext.ChangeTracker.Clear();
        }
        else
        {
            // Spec 0018 R5: 1 notificação por usuário por operação, para quem tem
            // reserva confirmada nas datas futuras afetadas (lidas sob a trava).
            if (textChanged)
            {
                await MatchNotifications.PublishAsync(
                    recipientsLookup,
                    notificationPublisher,
                    NotificationTypes.MatchUpdated,
                    match.OrganizerId,
                    match.Id,
                    evaluation.FutureOccurrences.Select(o => o.Id).ToList(),
                    MatchNotifications.ConfirmedOnly,
                    includeCount: evaluation.FutureOccurrences.Count > 1,
                    cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return UpdateSeriesResult.Updated(input.DryRun, match, location, results);
    }

    private async Task<Evaluation> EvaluateAsync(
        Match match,
        MatchLocation location,
        IReadOnlyList<MatchOccurrence> occurrences,
        UpdateSeriesInput input,
        MatchApprovalMode approvalMode,
        string normalizedState,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (match.Status == MatchStatus.Cancelled)
        {
            return Evaluation.Rejected(UpdateSeriesOutcome.MatchCancelled);
        }

        var future = occurrences
            .Where(o => o.Status == MatchOccurrenceStatus.Active && o.StartsAt > now)
            .OrderBy(o => o.StartsAt)
            .ThenBy(o => o.Id)
            .ToList();
        if (future.Count == 0)
        {
            return Evaluation.Rejected(UpdateSeriesOutcome.NoFutureOccurrences);
        }

        var withConfirmedOthers = await reservationStatusLookup.GetOccurrencesWithConfirmedOtherThanAsync(
            future.Select(o => o.Id).ToList(),
            match.OrganizerId,
            cancellationToken);

        var frozenChanged = MatchChangeDetection.FrozenMatchFieldsDiffer(
                match,
                input.Name,
                input.SportCategoryId,
                input.CompetitionLevelId,
                input.MinAge,
                input.MaxAge,
                input.IsFree,
                input.PricePerParticipant,
                approvalMode)
            || MatchChangeDetection.AddressDiffers(
                location,
                input.AddressStreet,
                input.AddressNeighborhood,
                input.AddressCity,
                normalizedState,
                input.AddressZipCode);
        if (frozenChanged && future.Any(o => withConfirmedOthers.Contains(o.Id)))
        {
            return Evaluation.Frozen(
                future.Where(o => withConfirmedOthers.Contains(o.Id))
                    .Select(o => new OccurrenceRef(o.Id, o.StartsAt))
                    .ToList());
        }

        return new Evaluation(null, [], future, withConfirmedOthers);
    }

    private static void ApplyMatchFields(
        Match match,
        MatchLocation location,
        UpdateSeriesInput input,
        MatchApprovalMode approvalMode,
        string normalizedState,
        Point? newCoordinates)
    {
        match.Name = input.Name.Trim();
        match.Description = input.Description;
        match.SportCategoryId = input.SportCategoryId;
        match.CompetitionLevelId = input.CompetitionLevelId;
        match.MinAge = input.MinAge;
        match.MaxAge = input.MaxAge;
        match.IsFree = input.IsFree;
        match.PricePerParticipant = input.IsFree ? null : input.PricePerParticipant;
        match.ApprovalMode = approvalMode;
        match.AdditionalInstructions = input.AdditionalInstructions;

        if (newCoordinates is not null)
        {
            location.Coordinates = newCoordinates;
        }

        location.AddressStreet = input.AddressStreet;
        location.AddressNeighborhood = input.AddressNeighborhood;
        location.AddressCity = input.AddressCity;
        location.AddressState = normalizedState;
        location.AddressZipCode = input.AddressZipCode;
    }

    private static SeriesOccurrenceResult ApplyToOccurrence(
        MatchOccurrence occurrence,
        bool hasConfirmedOthers,
        UpdateSeriesInput input,
        TimeOnly? startTime,
        DateTimeOffset now)
    {
        var applied = new List<string>();
        var skipped = new List<SkippedFields>();

        if (startTime is { } time && input.DurationMinutes is { } duration)
        {
            var localDate = occurrence.StartsAt.ToOffset(LocalOffset).Date;
            var newStart = new DateTimeOffset(localDate + time.ToTimeSpan(), LocalOffset).ToUniversalTime();
            var newEnd = newStart.AddMinutes(duration);

            if (newStart != occurrence.StartsAt || newEnd != occurrence.EndsAt)
            {
                string[] fields = ["startTime", "durationMinutes"];

                if (hasConfirmedOthers)
                {
                    skipped.Add(new SkippedFields(fields, SeriesSkipReasons.HasConfirmedParticipants));
                }
                else if (newStart <= now)
                {
                    skipped.Add(new SkippedFields(fields, SeriesSkipReasons.WouldStartInPast));
                }
                else
                {
                    occurrence.StartsAt = newStart;
                    occurrence.EndsAt = newEnd;
                    applied.AddRange(fields);
                }
            }
        }

        var minimumChanges = input.MinimumPlayers is { } requestedMinimum && requestedMinimum != occurrence.MinimumPlayers;
        var minimumApplies = minimumChanges && !hasConfirmedOthers;
        var minimumAfter = minimumApplies ? input.MinimumPlayers!.Value : occurrence.MinimumPlayers;
        var capacityAfter = occurrence.TotalCapacity;

        if (input.TotalCapacity is { } requestedCapacity && requestedCapacity != occurrence.TotalCapacity)
        {
            if (requestedCapacity < occurrence.ConfirmedCount + occurrence.ExternalConfirmedCount)
            {
                skipped.Add(new SkippedFields(["totalCapacity"], SeriesSkipReasons.CapacityBelowConfirmed));
            }
            else if (requestedCapacity < minimumAfter)
            {
                skipped.Add(new SkippedFields(["totalCapacity"], SeriesSkipReasons.MinimumAboveCapacity));
            }
            else
            {
                occurrence.TotalCapacity = requestedCapacity;
                capacityAfter = requestedCapacity;
                applied.Add("totalCapacity");
            }
        }

        if (minimumChanges)
        {
            if (hasConfirmedOthers)
            {
                skipped.Add(new SkippedFields(["minimumPlayers"], SeriesSkipReasons.HasConfirmedParticipants));
            }
            else if (minimumAfter > capacityAfter)
            {
                skipped.Add(new SkippedFields(["minimumPlayers"], SeriesSkipReasons.MinimumAboveCapacity));
            }
            else
            {
                occurrence.MinimumPlayers = minimumAfter;
                applied.Add("minimumPlayers");
            }
        }

        return new SeriesOccurrenceResult(occurrence.Id, occurrence.StartsAt, applied, skipped);
    }

    private sealed record Evaluation(
        UpdateSeriesOutcome? Rejection,
        IReadOnlyList<OccurrenceRef> Blocking,
        IReadOnlyList<MatchOccurrence> FutureOccurrences,
        IReadOnlySet<Guid> WithConfirmedOthers)
    {
        public static Evaluation Rejected(UpdateSeriesOutcome outcome) => new(outcome, [], [], new HashSet<Guid>());

        public static Evaluation Frozen(IReadOnlyList<OccurrenceRef> blocking) =>
            new(UpdateSeriesOutcome.MatchFrozen, blocking, [], new HashSet<Guid>());

        public UpdateSeriesResult ToFailure() =>
            Rejection == UpdateSeriesOutcome.MatchFrozen
                ? UpdateSeriesResult.Frozen(Blocking)
                : UpdateSeriesResult.Failed(Rejection!.Value);
    }
}
