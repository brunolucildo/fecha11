using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Fecha11.Shared.Contracts.Reservations;
using Fecha11.Shared.Contracts.Subscriptions;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="CreateMatchUseCase"/>.</summary>
public enum CreateMatchOutcome
{
    Created,
    ValidationFailed,
    InvalidSportCategory,
    InvalidCompetitionLevel,
    AddressNotGeocoded,

    /// <summary>Organizador sem assinatura já tem o máximo de partidas ativas (spec 0029, R1).</summary>
    MatchLimitReached,
}

/// <summary>Um erro de validação de negócio, com o campo do request a que se refere (controller traduz em <c>ModelState</c>).</summary>
public sealed record MatchValidationError(string Field, string Message);

/// <summary>Dados de entrada de <see cref="CreateMatchUseCase.ExecuteAsync"/> — já desserializados do request, antes de qualquer validação de negócio.</summary>
public sealed record CreateMatchInput(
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
    string AddressZipCode,
    string? RecurrenceType = null,
    string? RecurrenceEndDate = null,
    int? RecurrenceCount = null,
    int? PrefilledSlots = null);

/// <summary>
/// Resultado de <see cref="CreateMatchUseCase.ExecuteAsync"/> — carrega só os
/// dados relevantes para o <c>Outcome</c> (controller traduz em
/// <c>IActionResult</c>/Problem Details, nunca decide regra de negócio).
/// </summary>
public sealed class CreateMatchResult
{
    private CreateMatchResult(
        CreateMatchOutcome outcome,
        Match? match,
        IReadOnlyList<MatchOccurrence> occurrences,
        MatchLocation? location,
        IReadOnlyList<MatchValidationError> errors)
    {
        Outcome = outcome;
        Match = match;
        Occurrences = occurrences;
        Location = location;
        Errors = errors;
    }

    public CreateMatchOutcome Outcome { get; }

    public Match? Match { get; }

    /// <summary>Ocorrências geradas, ordenadas por <c>StartsAt</c>; vazia fora de <see cref="CreateMatchOutcome.Created"/>.</summary>
    public IReadOnlyList<MatchOccurrence> Occurrences { get; }

    public MatchLocation? Location { get; }

    public IReadOnlyList<MatchValidationError> Errors { get; }

    public static CreateMatchResult Created(Match match, IReadOnlyList<MatchOccurrence> occurrences, MatchLocation location) =>
        new(CreateMatchOutcome.Created, match, occurrences, location, []);

    public static CreateMatchResult ValidationFailed(IReadOnlyList<MatchValidationError> errors) =>
        new(CreateMatchOutcome.ValidationFailed, null, [], null, errors);

    public static CreateMatchResult InvalidSportCategory() =>
        new(CreateMatchOutcome.InvalidSportCategory, null, [], null, []);

    public static CreateMatchResult InvalidCompetitionLevel() =>
        new(CreateMatchOutcome.InvalidCompetitionLevel, null, [], null, []);

    public static CreateMatchResult AddressNotGeocoded() =>
        new(CreateMatchOutcome.AddressNotGeocoded, null, [], null, []);

    public static CreateMatchResult MatchLimitReached(int limit) =>
        new(CreateMatchOutcome.MatchLimitReached, null, [], null, []) { Limit = limit };

    /// <summary>Limite de partidas ativas sem assinatura; só em <see cref="CreateMatchOutcome.MatchLimitReached"/>.</summary>
    public int Limit { get; private init; }
}

/// <summary>
/// Caso de uso de criação de partida (R1–R7, R11 — spec 0006, fatia 1). Ordem
/// das etapas (plano, "Abordagem" #3): (a) validações puras primeiro (nome
/// com trim/tamanho mínimo, faixa etária, preço/gratuita com precisão e teto,
/// datas via <see cref="TimeProvider"/>, capacidade, UF/CEP, modo de
/// aprovação), (b) depois uma consulta de leitura ao banco para confirmar que
/// <c>SportCategoryId</c>/<c>CompetitionLevelId</c> existem (R1), (c) depois a
/// chamada a <see cref="IAddressGeocoder"/> para resolver <c>Coordinates</c> a
/// partir do endereço (R11), e só então (d) grava
/// <c>Match</c>+N <c>MatchOccurrence</c>+<c>MatchLocation</c> numa só
/// <c>SaveChangesAsync</c>. A recorrência (spec 0013) é validada e expandida
/// em <see cref="RecurrenceValidation"/> logo depois das validações puras e
/// antes de tocar o banco ou o geocodificador, que roda uma vez só.
///
/// <see cref="GeocodingUnavailableException"/> lançada por
/// <see cref="IAddressGeocoder.GeocodeAsync"/> não é capturada aqui — propaga
/// para o controller, que a traduz em <c>503 geocoding-unavailable</c>.
/// </summary>
public sealed class CreateMatchUseCase(
    DbContext dbContext,
    IAddressGeocoder addressGeocoder,
    IOrganizerReservationInitializer organizerReservationInitializer,
    IOrganizerSubscriptionLookup subscriptionLookup,
    TimeProvider timeProvider)
{
    /// <summary>Namespace (classid) da trava advisory de criação por organizador (spec 0029, A9).</summary>
    private const int MatchCreationLockClass = 0x0029_0001;

    public async Task<CreateMatchResult> ExecuteAsync(CreateMatchInput input, CancellationToken cancellationToken)
    {
        var errors = ValidatePure(input, timeProvider);
        if (errors.Count > 0)
        {
            return CreateMatchResult.ValidationFailed(errors);
        }

        if (!RecurrenceValidation.TryBuild(
                input.RecurrenceType,
                input.RecurrenceEndDate,
                input.RecurrenceCount,
                input.StartsAt,
                input.EndsAt,
                out var windows,
                out var recurrenceErrors))
        {
            return CreateMatchResult.ValidationFailed(recurrenceErrors);
        }

        if (!await MatchReferenceDataValidation.SportCategoryExistsAsync(dbContext, input.SportCategoryId, cancellationToken))
        {
            return CreateMatchResult.InvalidSportCategory();
        }

        if (!await MatchReferenceDataValidation.CompetitionLevelExistsAsync(dbContext, input.CompetitionLevelId, cancellationToken))
        {
            return CreateMatchResult.InvalidCompetitionLevel();
        }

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
            return CreateMatchResult.AddressNotGeocoded();
        }

        var now = timeProvider.GetUtcNow();
        var matchId = Guid.NewGuid();

        // Já validado por ValidatePure (TryParse + IsDefined + rejeição de
        // string numérica) — seguro usar Enum.Parse direto aqui.
        var approvalMode = Enum.Parse<MatchApprovalMode>(input.ApprovalMode, ignoreCase: true);

        var match = new Match
        {
            Id = matchId,
            OrganizerId = input.OrganizerId,
            Name = input.Name.Trim(),
            Description = input.Description,
            SportCategoryId = input.SportCategoryId,
            CompetitionLevelId = input.CompetitionLevelId,
            MinAge = input.MinAge,
            MaxAge = input.MaxAge,
            IsFree = input.IsFree,
            // R3: pricePerParticipant é ignorado e gravado como null quando a
            // partida é gratuita, mesmo que o request tenha enviado um valor.
            PricePerParticipant = input.IsFree ? null : input.PricePerParticipant,
            ApprovalMode = approvalMode,
            AdditionalInstructions = input.AdditionalInstructions,
            Status = MatchStatus.Active,
            ShareCode = await ShareCodeAllocator.GenerateUniqueAsync(dbContext, cancellationToken),
            CreatedAt = now,
        };

        // R3/R4: uma ocorrência por janela, cada uma com a capacidade do
        // template e o ConfirmedCount próprio (R5). Datas em UTC (R4, spec 0006).
        var occurrences = windows
            .Select(window => new MatchOccurrence
            {
                Id = Guid.NewGuid(),
                MatchId = matchId,
                StartsAt = window.StartsAt,
                EndsAt = window.EndsAt,
                TotalCapacity = input.TotalCapacity,
                MinimumPlayers = input.MinimumPlayers,
                Status = MatchOccurrenceStatus.Active,
                // Spec 0010 (D4/R12): o organizador é a primeira reserva
                // confirmada de cada ocorrência (a reserva é adicionada abaixo).
                ConfirmedCount = 1,
                // Spec 0033 (R5/R6): PrefilledSlots inclui o organizador; vale para todas as datas da série.
                ExternalConfirmedCount = (input.PrefilledSlots ?? 1) - 1,
            })
            .ToList();

        var location = new MatchLocation
        {
            Id = matchId,
            AddressStreet = input.AddressStreet,
            AddressNeighborhood = input.AddressNeighborhood,
            AddressCity = input.AddressCity,
            AddressState = input.AddressState.ToUpperInvariant(),
            AddressZipCode = input.AddressZipCode,
            // Point usa X = longitude, Y = latitude — ordem importa (plano,
            // "Contratos de dados").
            Coordinates = new Point(x: geocodingResult.Longitude, y: geocodingResult.Latitude) { SRID = 4326 },
        };

        dbContext.Set<Match>().Add(match);
        dbContext.Set<MatchOccurrence>().AddRange(occurrences);
        dbContext.Set<MatchLocation>().Add(location);

        // Reservas Confirmed do organizador (contrato de Shared, implementado
        // por Reservations): só adicionam ao DbContext, sem salvar — entram na
        // mesma SaveChangesAsync, junto com ConfirmedCount = 1.
        foreach (var occurrence in occurrences)
        {
            organizerReservationInitializer.Add(occurrence.Id, input.OrganizerId);
        }

        // Match + MatchOccurrence(s) + MatchLocation + reservas do organizador gravados numa única chamada
        // (atomicidade da transação implícita do EF Core) — nunca
        // parcialmente, só depois de a geocodificação ter sucesso.
        //
        // Limite de partidas ativas (spec 0029, R1/R2/A9): só com a cobrança ligada e para quem não tem direito
        // ao benefício. A contagem e a gravação rodam sob uma trava advisory por organizador (depois da
        // geocodificação, para não segurar a trava durante a chamada externa), senão duas criações simultâneas
        // passariam do limite.
        if (!subscriptionLookup.IsEnabled || await subscriptionLookup.IsEntitledAsync(input.OrganizerId, cancellationToken))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return CreateMatchResult.Created(match, occurrences, location);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var lockKey = BitConverter.ToInt32(input.OrganizerId.ToByteArray(), 0);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({MatchCreationLockClass}, {lockKey})",
            cancellationToken);

        var nowUtc = timeProvider.GetUtcNow();
        var activeMatches = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.OrganizerId == input.OrganizerId
                && m.Status == MatchStatus.Active
                && dbContext.Set<MatchOccurrence>().Any(o => o.MatchId == m.Id && o.Status == MatchOccurrenceStatus.Active && o.StartsAt > nowUtc))
            .CountAsync(cancellationToken);
        if (activeMatches >= subscriptionLookup.FreeActiveMatchLimit)
        {
            await transaction.RollbackAsync(cancellationToken);
            return CreateMatchResult.MatchLimitReached(subscriptionLookup.FreeActiveMatchLimit);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return CreateMatchResult.Created(match, occurrences, location);
    }

    /// <summary>
    /// Validação pura (nome, faixa etária, preço, datas, capacidade, UF/CEP,
    /// modo de aprovação) — delega para <see cref="MatchFieldValidation"/>,
    /// compartilhada com <c>UpdateMatchUseCase</c> (fatia 2), já que "PATCH
    /// revalida tudo que POST valida" (plano).
    /// </summary>
    private static List<MatchValidationError> ValidatePure(CreateMatchInput input, TimeProvider timeProvider)
    {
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
        errors.AddRange(MatchFieldValidation.ValidatePrefilledSlots(input.PrefilledSlots, input.TotalCapacity));
        return errors;
    }
}
