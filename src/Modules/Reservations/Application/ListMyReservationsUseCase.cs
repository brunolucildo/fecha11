using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>Subseção de "Minhas Participações" (spec 0012).</summary>
public enum MyReservationSection
{
    Confirmed,
    Pending,
    History,
    Cancelled,
}

/// <summary>Motivo de uma reserva aparecer em <see cref="MyReservationSection.Cancelled"/>.</summary>
public enum MyReservationReason
{
    Cancelled,
    Rejected,
    Removed,
    MatchCancelled,
    Expired,
}

/// <summary>Entrada de <see cref="ListMyReservationsUseCase.ExecuteAsync"/> — <c>UserId</c> sempre do claim do JWT.</summary>
public sealed record ListMyReservationsInput(Guid UserId, MyReservationSection Section, int Page, int PageSize);

/// <summary>
/// Item de "Minhas Participações"; nunca carrega organizador, endereço, coordenadas nem dados de terceiros.
/// <c>IsOrganizer</c> permanece no contrato, mas é sempre <c>false</c>: reservas do organizador nas próprias ocorrências não são listadas (spec 0013, P-6).
/// </summary>
public sealed record MyReservationItem(
    Guid ReservationId,
    MatchReservationStatus Status,
    MyReservationReason? Reason,
    Guid MatchId,
    Guid OccurrenceId,
    string MatchName,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string City,
    string State,
    string MatchStatus,
    string OccurrenceStatus,
    bool IsOrganizer,
    int AvailableSlots,
    int TotalCapacity,
    int ConfirmedCount);

public sealed record ListMyReservationsResult(
    IReadOnlyList<MyReservationItem> Items,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>
/// "Minhas Participações" (spec 0012, R1–R4/R8): reservas do próprio usuário
/// divididas em <c>Confirmed</c>, <c>Pending</c>, <c>History</c> e
/// <c>Cancelled</c>. Leitura pura. Como a seção depende de dados de Matches
/// (data e status da partida), lê a projeção das reservas do usuário (teto de
/// <see cref="ReadCap"/>, as mais recentes), obtém os resumos de ocorrência
/// por lote pelo contrato <see cref="IOccurrenceSummaryLookup"/> e
/// classifica/ordena/pagina em memória. <c>Waitlisted</c> é ignorada.
/// </summary>
public sealed class ListMyReservationsUseCase(
    DbContext dbContext,
    IOccurrenceSummaryLookup occurrenceSummaryLookup,
    TimeProvider timeProvider,
    ILogger<ListMyReservationsUseCase> logger)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Teto de <c>page</c>: evita overflow de <c>(page - 1) * pageSize</c> em <c>int</c>.</summary>
    public const int MaxPage = 10_000;

    /// <summary>Máximo de reservas do usuário lidas por requisição (escala do MVP).</summary>
    public const int ReadCap = 1_000;

    private const string ActiveStatus = "Active";
    private const string CancelledStatus = "Cancelled";

    private sealed record ReservationRow(
        Guid Id,
        Guid OccurrenceId,
        MatchReservationStatus Status,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    private sealed record Classified(
        ReservationRow Row,
        OccurrenceSummary Summary,
        MyReservationSection Section,
        MyReservationReason? Reason);

    public async Task<ListMyReservationsResult> ExecuteAsync(
        ListMyReservationsInput input,
        CancellationToken cancellationToken)
    {
        var page = Math.Clamp(input.Page, 1, MaxPage);
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);
        var now = timeProvider.GetUtcNow();

        var rows = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == input.UserId
                && reservation.Status != MatchReservationStatus.Waitlisted)
            .OrderByDescending(reservation => reservation.CreatedAt)
            .ThenByDescending(reservation => reservation.Id)
            .Take(ReadCap + 1)
            .Select(reservation => new ReservationRow(
                reservation.Id,
                reservation.OccurrenceId,
                reservation.Status,
                reservation.CreatedAt,
                reservation.UpdatedAt))
            .ToListAsync(cancellationToken);

        if (rows.Count > ReadCap)
        {
            logger.LogWarning(
                "Usuário com mais de {ReadCap} reservas: as mais antigas ficam fora de Minhas Participações.",
                ReadCap);
            rows = rows.Take(ReadCap).ToList();
        }

        // Ocorrências em que o usuário está na fila agora: a Waitlisted ativa não
        // é listada, mas esconde desfechos terminais antigos da mesma ocorrência.
        var waitlistedOccurrences = (await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.UserId == input.UserId
                && reservation.Status == MatchReservationStatus.Waitlisted)
            .Select(reservation => reservation.OccurrenceId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var summaries = await occurrenceSummaryLookup.GetAsync(
            rows.Select(row => row.OccurrenceId).Distinct().ToList(),
            cancellationToken);

        var occurrencesWithActiveReservation = rows
            .Where(row => row.Status is MatchReservationStatus.Pending or MatchReservationStatus.Confirmed)
            .Select(row => row.OccurrenceId)
            .ToHashSet();

        var latestTerminalPerOccurrence = rows
            .Where(row => row.Status is MatchReservationStatus.Rejected
                or MatchReservationStatus.Cancelled
                or MatchReservationStatus.Removed)
            .GroupBy(row => row.OccurrenceId)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(row => row.UpdatedAt).ThenByDescending(row => row.Id).First().Id);

        var selected = new List<Classified>();
        foreach (var row in rows)
        {
            // Ocorrência ausente no lookup: descartada sem erro.
            if (!summaries.TryGetValue(row.OccurrenceId, out var summary))
            {
                continue;
            }

            // O organizador não vê a reserva automática das próprias
            // ocorrências aqui; elas aparecem em /me/matches (spec 0013, P-6).
            if (summary.OrganizerId == input.UserId)
            {
                continue;
            }

            var (section, reason) = Classify(row, summary, now);

            if (section == MyReservationSection.Cancelled
                && row.Status is not (MatchReservationStatus.Pending or MatchReservationStatus.Confirmed)
                && (occurrencesWithActiveReservation.Contains(row.OccurrenceId)
                    || waitlistedOccurrences.Contains(row.OccurrenceId)
                    || latestTerminalPerOccurrence[row.OccurrenceId] != row.Id))
            {
                continue;
            }

            if (section == input.Section)
            {
                selected.Add(new Classified(row, summary, section, reason));
            }
        }

        var ordered = input.Section is MyReservationSection.Confirmed or MyReservationSection.Pending
            ? selected.OrderBy(item => item.Summary.StartsAt).ThenBy(item => item.Row.Id)
            : selected.OrderByDescending(item => item.Summary.StartsAt).ThenBy(item => item.Row.Id);

        var window = ordered.Skip((page - 1) * pageSize).Take(pageSize + 1).ToList();

        var items = window
            .Take(pageSize)
            .Select(item => ToItem(item))
            .ToList();

        return new ListMyReservationsResult(items, page, pageSize, window.Count > pageSize);
    }

    /// <summary>Tabela de decisão em ordem de prioridade (plano 0012, I1): cada reserva cai em exatamente uma seção.</summary>
    private static (MyReservationSection Section, MyReservationReason? Reason) Classify(
        ReservationRow row,
        OccurrenceSummary summary,
        DateTimeOffset now)
    {
        switch (row.Status)
        {
            case MatchReservationStatus.Rejected:
                return (MyReservationSection.Cancelled, MyReservationReason.Rejected);
            case MatchReservationStatus.Cancelled:
                return (MyReservationSection.Cancelled, MyReservationReason.Cancelled);
            case MatchReservationStatus.Removed:
                return (MyReservationSection.Cancelled, MyReservationReason.Removed);
        }

        if (summary.MatchStatus == CancelledStatus || summary.OccurrenceStatus == CancelledStatus)
        {
            return (MyReservationSection.Cancelled, MyReservationReason.MatchCancelled);
        }

        var isOpen = summary.MatchStatus == ActiveStatus
            && summary.OccurrenceStatus == ActiveStatus
            && summary.StartsAt > now;

        if (row.Status == MatchReservationStatus.Confirmed)
        {
            return isOpen
                ? (MyReservationSection.Confirmed, null)
                : (MyReservationSection.History, null);
        }

        return isOpen
            ? (MyReservationSection.Pending, null)
            : (MyReservationSection.Cancelled, MyReservationReason.Expired);
    }

    private static MyReservationItem ToItem(Classified item) => new(
        item.Row.Id,
        item.Row.Status,
        item.Reason,
        item.Summary.MatchId,
        item.Row.OccurrenceId,
        item.Summary.Name,
        item.Summary.SportCategoryId,
        item.Summary.StartsAt,
        item.Summary.City,
        item.Summary.State,
        item.Summary.MatchStatus,
        item.Summary.OccurrenceStatus,
        false,
        item.Summary.TotalCapacity - item.Summary.ConfirmedCount - item.Summary.ExternalConfirmedCount,
        item.Summary.TotalCapacity,
        item.Summary.ConfirmedCount);
}
