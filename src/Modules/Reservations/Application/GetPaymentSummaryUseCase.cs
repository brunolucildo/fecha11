using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

public enum GetPaymentSummaryOutcome
{
    Found,
    NotFound,
    NotOrganizer,
}

/// <summary>
/// Resumo de pagamento de uma ocorrência (spec 0028, R4). <c>Applicable = false</c> em partida gratuita
/// (todos os números zerados). Os valores usam o preço atual da partida (risco aceito no plano, A8).
/// </summary>
public sealed record PaymentSummary(
    bool Applicable,
    decimal? PricePerParticipant,
    int PaidCount,
    int PendingCount,
    decimal AmountPaid,
    decimal AmountPending);

public sealed record GetPaymentSummaryResult(GetPaymentSummaryOutcome Outcome, PaymentSummary? Summary = null);

/// <summary>
/// Quantos confirmados pagaram, quantos faltam e quanto falta receber, só para o organizador. Leitura pura
/// (<c>AsNoTracking</c>, sem trava); continua consultável com a ocorrência cancelada ou já encerrada.
/// Conta só reservas <c>Confirmed</c> que não são a do organizador.
/// </summary>
public sealed class GetPaymentSummaryUseCase(DbContext dbContext, IOccurrenceInfoProvider occurrenceInfoProvider)
{
    public async Task<GetPaymentSummaryResult> ExecuteAsync(
        Guid matchId,
        Guid occurrenceId,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        var info = await occurrenceInfoProvider.GetAsync(matchId, occurrenceId, cancellationToken);
        if (info is null)
        {
            return new GetPaymentSummaryResult(GetPaymentSummaryOutcome.NotFound);
        }

        if (info.OrganizerId != actingUserId)
        {
            return new GetPaymentSummaryResult(GetPaymentSummaryOutcome.NotOrganizer);
        }

        if (info.IsFree || info.PricePerParticipant is not { } price)
        {
            return new GetPaymentSummaryResult(
                GetPaymentSummaryOutcome.Found,
                new PaymentSummary(false, null, 0, 0, 0m, 0m));
        }

        var counts = await dbContext.Set<MatchReservation>()
            .AsNoTracking()
            .Where(reservation => reservation.OccurrenceId == occurrenceId
                && reservation.Status == MatchReservationStatus.Confirmed
                && reservation.UserId != info.OrganizerId)
            .GroupBy(reservation => reservation.PaymentStatus)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var paid = counts.FirstOrDefault(row => row.Status == ReservationPaymentStatus.Paid)?.Count ?? 0;
        var pending = counts.FirstOrDefault(row => row.Status == ReservationPaymentStatus.Pending)?.Count ?? 0;

        return new GetPaymentSummaryResult(
            GetPaymentSummaryOutcome.Found,
            new PaymentSummary(true, price, paid, pending, paid * price, pending * price));
    }
}
