namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>
/// Quem é o dono de uma reserva e em que ocorrência ela está (spec 0027). <paramref name="UserId"/> é de uso
/// interno entre módulos e nunca é serializado em resposta HTTP.
/// </summary>
/// <param name="ActiveStatus">Status da reserva quando vigente (<c>Pending</c>, <c>Confirmed</c> ou <c>Waitlisted</c>); <c>null</c> quando terminal.</param>
public sealed record ReservationParticipantInfo(Guid OccurrenceId, Guid UserId, ActiveReservationStatus? ActiveStatus);

/// <summary>
/// Contrato público (ADR 0003/0008) pelo qual o módulo Messages resolve o id opaco de uma reserva (o mesmo que
/// o painel do organizador já expõe) sem referenciar o módulo Reservations. Implementado por Reservations.
/// </summary>
public interface IReservationParticipantLookup
{
    /// <summary>Dono e ocorrência da reserva; <c>null</c> quando a reserva não existe.</summary>
    Task<ReservationParticipantInfo?> GetAsync(Guid reservationId, CancellationToken cancellationToken);
}
