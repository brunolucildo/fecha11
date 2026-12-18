using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Fecha11.Shared.Contracts.Reviews;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Entrada de <see cref="GetMatchDetailsUseCase.ExecuteAsync"/>.
/// <c>Latitude</c>/<c>Longitude</c> já chegam pareados e validados pelo
/// controller (os dois ou nenhum), mesma regra da listagem (spec 0008).
/// <c>UserId</c> é sempre o do claim do JWT (spec 0010: decide
/// <c>myReservationStatus</c> e a liberação do endereço).
/// <c>OccurrenceId</c> (spec 0013) chega como texto: inválido, inexistente ou de
/// outra partida resulta em <see cref="GetMatchDetailsOutcome.NotFound"/>;
/// ausente escolhe a ocorrência padrão (<see cref="OccurrenceSelection"/>).
/// </summary>
public sealed record GetMatchDetailsInput(
    Guid MatchId,
    Guid UserId,
    double? Latitude,
    double? Longitude,
    string? OccurrenceId = null);

/// <summary>Uma data da partida na lista de detalhes (spec 0013): sem dados de terceiros.</summary>
/// <param name="AvailableSlots"><c>TotalCapacity - ConfirmedCount - ExternalConfirmedCount</c> da ocorrência.</param>
public sealed record MatchDetailsOccurrence(
    Guid OccurrenceId,
    DateTimeOffset StartsAt,
    MatchOccurrenceStatus Status,
    int AvailableSlots,
    int? PrefilledSlots = null);

/// <summary>
/// Um confirmado na escalação do detalhe (spec 0034, R10): só a foto e se é o próprio usuário.
/// Deliberadamente sem id, nome nem e-mail.
/// </summary>
public sealed record MatchConfirmedParticipant(string? PhotoUrl, bool IsMe);

/// <summary>
/// Endereço completo liberado só ao dono de reserva <c>Confirmed</c> (o
/// organizador sempre; spec 0010, R10). Coordenadas nunca fazem parte.
/// </summary>
public sealed record MatchAddress(string Street, string ZipCode);

/// <summary>
/// Detalhes de uma partida (R1–R3, spec 0009) — registro de Application, nunca
/// o DTO de Presentation. Deliberadamente sem coordenadas, <c>OrganizerId</c>
/// ou e-mail: a localização é aproximada (bairro/cidade/UF + distância
/// arredondada) e rua/CEP só entram em <paramref name="Address"/> para o dono
/// de reserva <c>Confirmed</c> (spec 0010, R10).
/// </summary>
/// <param name="AvailableSlots">Vagas reais: <c>TotalCapacity - ConfirmedCount - ExternalConfirmedCount</c> (R9/R11).</param>
/// <param name="PrefilledSlots">Escalação pré-preenchida (externos + organizador); só para o organizador, <c>null</c> para os demais.</param>
/// <param name="ConfirmedCount">Reservas confirmadas na ocorrência (a escalação mostra só a contagem).</param>
/// <param name="MyReservationStatus">Status (<c>Pending</c>, <c>Confirmed</c> ou <c>Waitlisted</c>) da reserva vigente do usuário autenticado; <c>null</c> sem ela.</param>
/// <param name="MyReservationId">Id da reserva vigente do usuário; <c>null</c> sem ela.</param>
/// <param name="IsOrganizer">O usuário autenticado é o organizador da partida (nunca expõe o id).</param>
/// <param name="MyPaymentStatus">Pagamento do próprio usuário (spec 0028): só com reserva <c>Confirmed</c>, partida paga e usuário que não é o organizador; <c>null</c> nos demais casos.</param>
/// <param name="MyLastOutcome">Desfecho (<c>Rejected</c>/<c>Removed</c>) da reserva mais recente quando não há reserva ativa; <c>null</c> caso contrário.</param>
/// <param name="Address">Rua e CEP; <c>null</c> quando o usuário não tem reserva <c>Confirmed</c> (nem é o organizador).</param>
/// <param name="OrganizerDisplayName">Nome de exibição do organizador; texto "Organizador" quando o módulo Users não resolve um nome.</param>
/// <param name="DistanceKm">Distância em km, 1 casa decimal; <c>null</c> sem localização de referência válida.</param>
/// <param name="OccurrenceCount">Total de ocorrências da partida (1 na partida única).</param>
/// <param name="Occurrences">Todas as ocorrências da partida, ordenadas por <c>StartsAt</c>.</param>
/// <param name="OccurrenceStatus">Status da ocorrência exibida (<c>Active</c> ou <c>Cancelled</c>).</param>
/// <param name="ConfirmedParticipants">Confirmados da ocorrência exibida que têm foto ou são o próprio usuário (máx. 10), em ordem sem relação com a de entrada.</param>
/// <param name="ShareCode">Código do link curto (spec 0038): vai a qualquer usuário autenticado que já vê a partida; nunca em rota anônima.</param>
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
    int AvailableSlots,
    int ConfirmedCount,
    ActiveReservationStatus? MyReservationStatus,
    Guid? MyReservationId,
    bool IsOrganizer,
    ReservationOutcome? MyLastOutcome,
    string OrganizerDisplayName,
    string Neighborhood,
    string City,
    string State,
    MatchAddress? Address,
    double? DistanceKm,
    int OccurrenceCount,
    IReadOnlyList<MatchDetailsOccurrence> Occurrences,
    MatchOccurrenceStatus OccurrenceStatus,
    string ShareCode,
    bool PlaceImageUsed = false,
    MatchCoverImageSource CoverImageSource = MatchCoverImageSource.None,
    string? CoverImageKey = null,
    OrganizerRating? OrganizerRating = null,
    MyPaymentStatus? MyPaymentStatus = null,
    int? PrefilledSlots = null,
    IReadOnlyList<MatchConfirmedParticipant>? ConfirmedParticipants = null);

public enum GetMatchDetailsOutcome { Found, NotFound, Cancelled }

/// <summary>Resultado tipado de <see cref="GetMatchDetailsUseCase"/>; <see cref="Details"/> só é não nulo em <see cref="GetMatchDetailsOutcome.Found"/>.</summary>
public sealed record GetMatchDetailsResult(GetMatchDetailsOutcome Outcome, MatchDetails? Details = null);

/// <summary>
/// Caso de uso de detalhes da partida (R1–R3, R6, spec 0009 — fatia 1a).
/// Carrega <see cref="Match"/> + a ocorrência escolhida
/// (<see cref="OccurrenceSelection"/>) + <see cref="MatchLocation"/> por joins no <see cref="DbContext"/> (só
/// entidades do próprio módulo) e resolve o nome do organizador pelo contrato
/// <see cref="IUserDisplayNameLookup"/> (nunca referencia o módulo Users); o
/// status da reserva do usuário vem de <see cref="IReservationStatusLookup"/>
/// (nunca referencia entidades de Reservations).
/// Partida cancelada → <see cref="GetMatchDetailsOutcome.Cancelled"/>;
/// inexistente → <see cref="GetMatchDetailsOutcome.NotFound"/>. Partida já
/// passada é exibida normalmente.
/// </summary>
public sealed class GetMatchDetailsUseCase(
    DbContext dbContext,
    IUserDisplayNameLookup userDisplayNameLookup,
    IReservationStatusLookup reservationStatusLookup,
    IOrganizerRatingLookup organizerRatingLookup,
    IOccurrenceRecipientsLookup recipientsLookup,
    IUserPhotoLookup userPhotoLookup,
    TimeProvider timeProvider)
{
    private const string FallbackOrganizerName = "Organizador";

    /// <summary>Máximo de rostos na escalação do detalhe (spec 0034, R10).</summary>
    internal const int MaxConfirmedParticipants = 10;

    public async Task<GetMatchDetailsResult> ExecuteAsync(GetMatchDetailsInput input, CancellationToken cancellationToken)
    {
        // Point usa X = longitude, Y = latitude (mesma regra da listagem).
        Point? referencePoint = input.Latitude is { } latitude && input.Longitude is { } longitude
            ? new Point(x: longitude, y: latitude) { SRID = 4326 }
            : null;

        var occurrences = await OccurrenceSelection.LoadOrderedAsync(dbContext, input.MatchId, cancellationToken);
        var occurrence = OccurrenceSelection.Choose(occurrences, input.OccurrenceId, timeProvider.GetUtcNow());
        if (occurrence is null)
        {
            return new GetMatchDetailsResult(GetMatchDetailsOutcome.NotFound);
        }

        // Rua/CEP entram na linha intermediária, mas só saem do caso de uso
        // para quem tem reserva Confirmed; Coordinates só entra na expressão
        // de distância (traduzida para ST_Distance), nunca no resultado.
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
                .Select(x => new DetailsRow(
                    x.match.Id,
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
                    x.location.AddressStreet,
                    x.location.AddressNeighborhood,
                    x.location.AddressCity,
                    x.location.AddressState,
                    x.location.AddressZipCode,
                    x.location.Coordinates.Distance(referencePoint) / 1000.0,
                    x.match.CoverImageSource,
                    x.match.CoverImageKey,
                    x.match.ShareCode,
                    x.match.PlaceImageUsed))
                .FirstOrDefaultAsync(cancellationToken)
            : await baseQuery
                .Select(x => new DetailsRow(
                    x.match.Id,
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
                    x.location.AddressStreet,
                    x.location.AddressNeighborhood,
                    x.location.AddressCity,
                    x.location.AddressState,
                    x.location.AddressZipCode,
                    (double?)null,
                    x.match.CoverImageSource,
                    x.match.CoverImageKey,
                    x.match.ShareCode,
                    x.match.PlaceImageUsed))
                .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return new GetMatchDetailsResult(GetMatchDetailsOutcome.NotFound);
        }

        if (row.Status == MatchStatus.Cancelled)
        {
            return new GetMatchDetailsResult(GetMatchDetailsOutcome.Cancelled);
        }

        var myReservation = await reservationStatusLookup.GetMyReservationAsync(
            input.UserId,
            occurrence.Id,
            cancellationToken);
        var myReservationStatus = myReservation.ActiveStatus;
        var isOrganizer = row.OrganizerId == input.UserId;

        // R10: o organizador sempre vê o endereço; os demais só com reserva
        // Confirmed (Pending e Waitlisted não liberam).
        var address = isOrganizer || myReservationStatus == ActiveReservationStatus.Confirmed
            ? new MatchAddress(row.AddressStreet, row.AddressZipCode)
            : null;

        var organizerDisplayName = await userDisplayNameLookup.GetDisplayNameAsync(row.OrganizerId, cancellationToken)
            ?? FallbackOrganizerName;

        var organizerRatings = await organizerRatingLookup.GetAsync([row.OrganizerId], cancellationToken);
        OrganizerRating? organizerRating = organizerRatings.TryGetValue(row.OrganizerId, out var found) ? found : null;

        var confirmedParticipants = await LoadConfirmedParticipantsAsync(occurrence.Id, input.UserId, cancellationToken);

        // Arredondado a 1 casa decimal no back: mitiga trilateração por
        // chamadas com pontos arbitrários (plano 0009, D6).
        var distanceKm = row.DistanceKm is { } rawDistance
            ? Math.Round(rawDistance, 1, MidpointRounding.AwayFromZero)
            : (double?)null;

        return new GetMatchDetailsResult(
            GetMatchDetailsOutcome.Found,
            new MatchDetails(
                row.MatchId,
                occurrence.Id,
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
                occurrence.StartsAt,
                occurrence.EndsAt,
                occurrence.TotalCapacity,
                occurrence.MinimumPlayers,
                occurrence.TotalCapacity - occurrence.ConfirmedCount - occurrence.ExternalConfirmedCount,
                occurrence.ConfirmedCount,
                myReservationStatus,
                myReservation.ActiveReservationId,
                isOrganizer,
                myReservation.LastOutcome,
                organizerDisplayName,
                row.Neighborhood,
                row.City,
                row.State,
                address,
                distanceKm,
                occurrences.Count,
                occurrences
                    .Select(o => new MatchDetailsOccurrence(o.Id, o.StartsAt, o.Status, o.TotalCapacity - o.ConfirmedCount - o.ExternalConfirmedCount,
                        isOrganizer ? o.ExternalConfirmedCount + 1 : null))
                    .ToList(),
                occurrence.Status,
                row.ShareCode,
                row.PlaceImageUsed,
                row.CoverImageSource,
                row.CoverImageKey,
                organizerRating,
                !row.IsFree && !isOrganizer && myReservationStatus == ActiveReservationStatus.Confirmed
                    ? myReservation.PaymentStatus
                    : null,
                isOrganizer ? occurrence.ExternalConfirmedCount + 1 : null,
                confirmedParticipants));
    }

    /// <summary>
    /// Escalação com fotos (spec 0034, R10): confirmados da ocorrência (contrato de Reservations) e fotos
    /// em lote (contrato de Users, sem N+1). Entra só quem tem foto ou é o próprio usuário; o organizador
    /// é um confirmado como os demais. A ordem é a da URL da foto (chave aleatória, sem id), com os sem
    /// foto no fim: estável, mas sem relação com a ordem de entrada nem com o papel. Se o corte de 10
    /// deixaria o próprio usuário de fora, ele ocupa a última vaga.
    /// </summary>
    private async Task<IReadOnlyList<MatchConfirmedParticipant>> LoadConfirmedParticipantsAsync(
        Guid occurrenceId,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        var recipients = await recipientsLookup.GetRecipientsAsync(
            [occurrenceId],
            [ActiveReservationStatus.Confirmed],
            cancellationToken);
        var userIds = recipients.Select(r => r.UserId).Distinct().ToList();
        if (userIds.Count == 0)
        {
            return [];
        }

        var photos = await userPhotoLookup.GetPhotoUrlsAsync(userIds, cancellationToken);
        var candidates = userIds
            .Select(id => new MatchConfirmedParticipant(photos.GetValueOrDefault(id), id == currentUserId))
            .Where(p => p.PhotoUrl is not null || p.IsMe)
            .OrderBy(p => p.PhotoUrl is null)
            .ThenBy(p => p.PhotoUrl, StringComparer.Ordinal)
            .ToList();

        if (candidates.Count <= MaxConfirmedParticipants)
        {
            return candidates;
        }

        var kept = candidates.Take(MaxConfirmedParticipants).ToList();
        if (!kept.Any(p => p.IsMe))
        {
            kept[^1] = candidates.First(p => p.IsMe);
        }

        return kept
            .OrderBy(p => p.PhotoUrl is null)
            .ThenBy(p => p.PhotoUrl, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Linha intermediária da consulta; <c>OrganizerId</c>, <c>Status</c> e o endereço completo não saem do caso de uso sem a checagem de R10.</summary>
    private sealed record DetailsRow(
        Guid MatchId,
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
        string AddressStreet,
        string Neighborhood,
        string City,
        string State,
        string AddressZipCode,
        double? DistanceKm,
        MatchCoverImageSource CoverImageSource,
        string? CoverImageKey,
        string ShareCode,
        bool PlaceImageUsed);
}
