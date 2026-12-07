using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Entrada de <see cref="GetMatchDetailsUseCase.ExecuteAsync"/>.
/// <c>Latitude</c>/<c>Longitude</c> já chegam pareados e validados pelo
/// controller (os dois ou nenhum), mesma regra da listagem (spec 0008).
/// </summary>
public sealed record GetMatchDetailsInput(Guid MatchId, double? Latitude, double? Longitude);

/// <summary>
/// Detalhes de uma partida (R1–R3, spec 0009) — registro de Application, nunca
/// o DTO de Presentation. Deliberadamente sem rua, CEP, coordenadas,
/// <c>OrganizerId</c> ou e-mail: a localização só é exposta de forma
/// aproximada (bairro/cidade/UF + distância arredondada).
/// </summary>
/// <param name="OrganizerDisplayName">Nome de exibição do organizador; texto "Organizador" quando o módulo Users não resolve um nome.</param>
/// <param name="DistanceKm">Distância em km, 1 casa decimal; <c>null</c> sem localização de referência válida.</param>
public sealed record MatchDetails(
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
    MatchApprovalMode ApprovalMode,
    string? AdditionalInstructions,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    int TotalCapacity,
    int MinimumPlayers,
    string OrganizerDisplayName,
    string Neighborhood,
    string City,
    string State,
    double? DistanceKm);

public enum GetMatchDetailsOutcome { Found, NotFound, Cancelled }

/// <summary>Resultado tipado de <see cref="GetMatchDetailsUseCase"/>; <see cref="Details"/> só é não nulo em <see cref="GetMatchDetailsOutcome.Found"/>.</summary>
public sealed record GetMatchDetailsResult(GetMatchDetailsOutcome Outcome, MatchDetails? Details = null);

/// <summary>
/// Caso de uso de detalhes da partida (R1–R3, R6, spec 0009 — fatia 1a).
/// Carrega <see cref="Match"/> + a ocorrência de menor <c>StartsAt</c> +
/// <see cref="MatchLocation"/> por joins no <see cref="DbContext"/> (só
/// entidades do próprio módulo) e resolve o nome do organizador pelo contrato
/// <see cref="IUserDisplayNameLookup"/> (nunca referencia o módulo Users).
/// Partida cancelada → <see cref="GetMatchDetailsOutcome.Cancelled"/>;
/// inexistente → <see cref="GetMatchDetailsOutcome.NotFound"/>. Partida já
/// passada é exibida normalmente.
/// </summary>
public sealed class GetMatchDetailsUseCase(DbContext dbContext, IUserDisplayNameLookup userDisplayNameLookup)
{
    private const string FallbackOrganizerName = "Organizador";

    public async Task<GetMatchDetailsResult> ExecuteAsync(GetMatchDetailsInput input, CancellationToken cancellationToken)
    {
        // Point usa X = longitude, Y = latitude (mesma regra da listagem).
        Point? referencePoint = input.Latitude is { } latitude && input.Longitude is { } longitude
            ? new Point(x: longitude, y: latitude) { SRID = 4326 }
            : null;

        // A ocorrência exibida é a de menor StartsAt (hoje só existe uma).
        // Projeta apenas campos não sensíveis; Coordinates só entra na
        // expressão de distância (traduzida para ST_Distance), nunca no
        // resultado.
        var baseQuery = dbContext.Set<Match>()
            .AsNoTracking()
            .Where(match => match.Id == input.MatchId)
            .Join(
                dbContext.Set<MatchLocation>().AsNoTracking(),
                match => match.Id,
                location => location.Id,
                (match, location) => new { match, location });

        var row = referencePoint is not null
            ? await baseQuery
                .SelectMany(
                    x => dbContext.Set<MatchOccurrence>()
                        .Where(occurrence => occurrence.MatchId == x.match.Id)
                        .OrderBy(occurrence => occurrence.StartsAt)
                        .ThenBy(occurrence => occurrence.Id)
                        .Take(1),
                    (x, occurrence) => new DetailsRow(
                        x.match.Id,
                        occurrence.Id,
                        x.match.Name,
                        x.match.Description,
                        x.match.SportCategoryId,
                        x.match.CompetitionLevelId,
                        x.match.MinAge,
                        x.match.MaxAge,
                        x.match.IsFree,
                        x.match.PricePerParticipant,
                        x.match.ApprovalMode,
                        x.match.AdditionalInstructions,
                        x.match.Status,
                        x.match.OrganizerId,
                        occurrence.StartsAt,
                        occurrence.EndsAt,
                        occurrence.TotalCapacity,
                        occurrence.MinimumPlayers,
                        x.location.AddressNeighborhood,
                        x.location.AddressCity,
                        x.location.AddressState,
                        x.location.Coordinates.Distance(referencePoint) / 1000.0))
                .FirstOrDefaultAsync(cancellationToken)
            : await baseQuery
                .SelectMany(
                    x => dbContext.Set<MatchOccurrence>()
                        .Where(occurrence => occurrence.MatchId == x.match.Id)
                        .OrderBy(occurrence => occurrence.StartsAt)
                        .ThenBy(occurrence => occurrence.Id)
                        .Take(1),
                    (x, occurrence) => new DetailsRow(
                        x.match.Id,
                        occurrence.Id,
                        x.match.Name,
                        x.match.Description,
                        x.match.SportCategoryId,
                        x.match.CompetitionLevelId,
                        x.match.MinAge,
                        x.match.MaxAge,
                        x.match.IsFree,
                        x.match.PricePerParticipant,
                        x.match.ApprovalMode,
                        x.match.AdditionalInstructions,
                        x.match.Status,
                        x.match.OrganizerId,
                        occurrence.StartsAt,
                        occurrence.EndsAt,
                        occurrence.TotalCapacity,
                        occurrence.MinimumPlayers,
                        x.location.AddressNeighborhood,
                        x.location.AddressCity,
                        x.location.AddressState,
                        (double?)null))
                .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return new GetMatchDetailsResult(GetMatchDetailsOutcome.NotFound);
        }

        if (row.Status == MatchStatus.Cancelled)
        {
            return new GetMatchDetailsResult(GetMatchDetailsOutcome.Cancelled);
        }

        var organizerDisplayName = await userDisplayNameLookup.GetDisplayNameAsync(row.OrganizerId, cancellationToken)
            ?? FallbackOrganizerName;

        // Arredondado a 1 casa decimal no back: mitiga trilateração por
        // chamadas com pontos arbitrários (plano 0009, D6).
        var distanceKm = row.DistanceKm is { } rawDistance
            ? Math.Round(rawDistance, 1, MidpointRounding.AwayFromZero)
            : (double?)null;

        return new GetMatchDetailsResult(
            GetMatchDetailsOutcome.Found,
            new MatchDetails(
                row.MatchId,
                row.OccurrenceId,
                row.Name,
                row.Description,
                row.SportCategoryId,
                row.CompetitionLevelId,
                row.MinAge,
                row.MaxAge,
                row.IsFree,
                row.PricePerParticipant,
                row.ApprovalMode,
                row.AdditionalInstructions,
                row.StartsAt,
                row.EndsAt,
                row.TotalCapacity,
                row.MinimumPlayers,
                organizerDisplayName,
                row.Neighborhood,
                row.City,
                row.State,
                distanceKm));
    }

    /// <summary>Linha intermediária da consulta; <c>OrganizerId</c> e <c>Status</c> não saem do caso de uso.</summary>
    private sealed record DetailsRow(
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
        MatchApprovalMode ApprovalMode,
        string? AdditionalInstructions,
        MatchStatus Status,
        Guid OrganizerId,
        DateTimeOffset StartsAt,
        DateTimeOffset EndsAt,
        int TotalCapacity,
        int MinimumPlayers,
        string Neighborhood,
        string City,
        string State,
        double? DistanceKm);
}
