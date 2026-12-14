using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

public enum ListReservationsOutcome
{
    Found,
    NotFound,
    NotOrganizer,
}

/// <summary>Entrada de <see cref="ListReservationsUseCase.ExecuteAsync"/> — <c>ActingUserId</c> sempre do claim do JWT.</summary>
public sealed record ListReservationsInput(
    Guid MatchId,
    Guid OccurrenceId,
    Guid ActingUserId,
    MatchReservationStatus Status,
    int Page,
    int PageSize);

/// <summary>
/// Item da lista do organizador: nunca expõe e-mail, telefone, data de nascimento nem <c>userId</c>.
/// <c>PhotoUrl</c> (spec 0034, R10) é a URL pública da foto de perfil ou <c>null</c>; só o organizador acessa esta lista.
/// </summary>
public sealed record ReservationListItem(
    Guid ReservationId,
    string DisplayName,
    MatchReservationStatus Status,
    DateTimeOffset CreatedAt,
    bool IsOrganizer,
    ReservationPaymentStatus? PaymentStatus,
    string? PhotoUrl);

public sealed record ListReservationsResult(
    ListReservationsOutcome Outcome,
    IReadOnlyList<ReservationListItem> Items,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>
/// Lista paginada de solicitações (<c>Pending</c>), participantes
/// (<c>Confirmed</c>) ou fila de espera (<c>Waitlisted</c>) de uma ocorrência, só para o organizador (spec 0011, R1).
/// Leitura pura: <c>AsNoTracking</c>, sem lock e sem transação; permitida com a
/// ocorrência fechada. Paginação offset/limit (ADR 0011): busca
/// <c>pageSize + 1</c> linhas para decidir <c>hasNextPage</c> sem contar.
/// Spec 0028: em <c>Confirmed</c>, partida paga e reserva que não é do organizador, o item traz o
/// <c>PaymentStatus</c>; nos demais casos ele é <c>null</c>. Ordem estável: <c>CreatedAt</c> ascendente, desempate por <c>Id</c>.
/// </summary>
public sealed class ListReservationsUseCase(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfoProvider,
    IUserDisplayNameLookup userDisplayNameLookup,
    IUserPhotoLookup userPhotoLookup)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Teto de <c>page</c>: evita overflow de <c>(page - 1) * pageSize</c> em <c>int</c>.</summary>
    public const int MaxPage = 10_000;

    private const string FallbackDisplayName = "Participante";

    public async Task<ListReservationsResult> ExecuteAsync(
        ListReservationsInput input,
        CancellationToken cancellationToken)
    {
        var page = Math.Clamp(input.Page, 1, MaxPage);
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);

        var info = await occurrenceInfoProvider.GetAsync(input.MatchId, input.OccurrenceId, cancellationToken);
        if (info is null)
        {
            return Empty(ListReservationsOutcome.NotFound, page, pageSize);
        }

        if (info.OrganizerId != input.ActingUserId)
        {
            return Empty(ListReservationsOutcome.NotOrganizer, page, pageSize);
        }

        var rows = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.OccurrenceId == input.OccurrenceId && reservation.Status == input.Status)
            .OrderBy(reservation => reservation.CreatedAt)
            .ThenBy(reservation => reservation.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .Select(reservation => new { reservation.Id, reservation.UserId, reservation.Status, reservation.CreatedAt, reservation.PaymentStatus })
            .ToListAsync(cancellationToken);

        var hasNextPage = rows.Count > pageSize;
        var pageRows = rows.Take(pageSize).ToList();

        var names = await userDisplayNameLookup.GetDisplayNamesAsync(
            pageRows.Select(row => row.UserId).ToList(),
            cancellationToken);

        var photos = await userPhotoLookup.GetPhotoUrlsAsync(
            pageRows.Select(row => row.UserId).ToList(),
            cancellationToken);

        var items = pageRows
            .Select(row => new ReservationListItem(
                row.Id,
                names.GetValueOrDefault(row.UserId) ?? FallbackDisplayName,
                row.Status,
                row.CreatedAt,
                row.UserId == info.OrganizerId,
                row.Status == MatchReservationStatus.Confirmed && !info.IsFree && row.UserId != info.OrganizerId
                    ? row.PaymentStatus
                    : null,
                photos.GetValueOrDefault(row.UserId)))
            .ToList();

        return new ListReservationsResult(ListReservationsOutcome.Found, items, page, pageSize, hasNextPage);
    }

    private static ListReservationsResult Empty(ListReservationsOutcome outcome, int page, int pageSize) =>
        new(outcome, [], page, pageSize, false);
}
