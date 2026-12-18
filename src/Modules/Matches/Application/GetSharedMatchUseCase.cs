using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Reviews;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Entrada de <see cref="GetSharedMatchUseCase.ExecuteAsync"/>; ambos chegam crus do cliente.</summary>
public sealed record GetSharedMatchInput(string? Code, string? OccurrenceId = null);

/// <summary>
/// Projeção pública do link curto (spec 0038, R3) — registro de Application, nunca o DTO
/// de Presentation. Só os campos aprovados: sem descrição, endereço de rua/CEP, coordenadas,
/// organizador (id ou nome), participantes, contagens de confirmados ou código.
/// </summary>
public sealed record SharedMatch(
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
    MatchCoverImageSource CoverImageSource,
    string? CoverImageKey,
    OrganizerRating? OrganizerRating,
    string Neighborhood,
    string City,
    string State,
    string OccurrenceStatus,
    Guid? NextOccurrenceId);

public enum GetSharedMatchOutcome { Found, NotFound }

/// <summary>Resultado tipado de <see cref="GetSharedMatchUseCase"/>; <see cref="Match"/> só é não nulo em <see cref="GetSharedMatchOutcome.Found"/>.</summary>
public sealed record GetSharedMatchResult(GetSharedMatchOutcome Outcome, SharedMatch? Match = null);

/// <summary>
/// Caso de uso anônimo do link curto (spec 0038, R3–R5, R13). Código mal formado, inexistente
/// e de partida cancelada voltam o mesmo <see cref="GetSharedMatchOutcome.NotFound"/> (sem
/// enumeração de estado). A ocorrência segue <see cref="OccurrenceSelection"/>; <c>occurrenceId</c>
/// inválido ou de outra partida também é <c>NotFound</c>. Ocorrência cancelada ou já encerrada
/// continua <c>Found</c>, com <c>NextOccurrenceId</c> apontando a próxima ativa futura (ou nulo).
/// </summary>
public sealed class GetSharedMatchUseCase(
    DbContext dbContext,
    TimeProvider timeProvider,
    IOrganizerRatingLookup organizerRatingLookup)
{
    public async Task<GetSharedMatchResult> ExecuteAsync(GetSharedMatchInput input, CancellationToken cancellationToken)
    {
        var code = ShareCodeGenerator.Normalize(input.Code);
        if (!ShareCodeGenerator.IsValidFormat(code))
        {
            return new GetSharedMatchResult(GetSharedMatchOutcome.NotFound);
        }

        var match = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.ShareCode == code && m.Status != MatchStatus.Cancelled)
            .Join(
                dbContext.Set<MatchLocation>().AsNoTracking(),
                m => m.Id,
                location => location.Id,
                (m, location) => new
                {
                    m.Id,
                    m.Name,
                    m.SportCategoryId,
                    m.CompetitionLevelId,
                    m.IsFree,
                    m.PricePerParticipant,
                    m.CoverImageSource,
                    m.CoverImageKey,
                    m.OrganizerId,
                    location.AddressNeighborhood,
                    location.AddressCity,
                    location.AddressState,
                })
            .FirstOrDefaultAsync(cancellationToken);

        if (match is null)
        {
            return new GetSharedMatchResult(GetSharedMatchOutcome.NotFound);
        }

        var now = timeProvider.GetUtcNow();
        var occurrences = await OccurrenceSelection.LoadOrderedAsync(dbContext, match.Id, cancellationToken);
        var occurrence = OccurrenceSelection.Choose(occurrences, input.OccurrenceId, now);
        if (occurrence is null)
        {
            return new GetSharedMatchResult(GetSharedMatchOutcome.NotFound);
        }

        var unavailable = occurrence.Status == MatchOccurrenceStatus.Cancelled
            || (occurrence.Status == MatchOccurrenceStatus.Active && occurrence.EndsAt <= now);
        Guid? nextOccurrenceId = unavailable
            ? occurrences
                .FirstOrDefault(o => o.Id != occurrence.Id && o.Status == MatchOccurrenceStatus.Active && o.StartsAt > now)
                ?.Id
            : null;

        var ratings = await organizerRatingLookup.GetAsync([match.OrganizerId], cancellationToken);

        return new GetSharedMatchResult(
            GetSharedMatchOutcome.Found,
            new SharedMatch(
                match.Id,
                occurrence.Id,
                match.Name,
                match.SportCategoryId,
                match.CompetitionLevelId,
                occurrence.StartsAt,
                occurrence.EndsAt,
                match.IsFree,
                match.PricePerParticipant,
                occurrence.TotalCapacity,
                occurrence.TotalCapacity - occurrence.ConfirmedCount - occurrence.ExternalConfirmedCount,
                match.CoverImageSource,
                match.CoverImageKey,
                ratings.TryGetValue(match.OrganizerId, out var rating) ? rating : null,
                match.AddressNeighborhood,
                match.AddressCity,
                match.AddressState,
                occurrence.Status.ToString(),
                nextOccurrenceId));
    }
}
