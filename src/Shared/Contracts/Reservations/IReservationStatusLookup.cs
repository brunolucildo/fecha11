namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>
/// Status da reserva vigente do usuário (que ocupa a vaga, a pede ou espera por
/// ela), como o módulo Matches precisa enxergar. <c>Waitlisted</c> não ocupa vaga.
/// </summary>
public enum ActiveReservationStatus
{
    Pending,
    Confirmed,
    Waitlisted,
}

/// <summary>Desfecho terminal, não iniciado pelo próprio usuário, da última reserva dele na ocorrência.</summary>
public enum ReservationOutcome
{
    Rejected,
    Removed,
}

/// <summary>Pagamento (combinado fora do app, spec 0028) da reserva vigente do usuário, como o módulo Matches precisa enxergar.</summary>
public enum MyPaymentStatus
{
    Pending,
    Paid,
}

/// <summary>
/// Situação do usuário numa ocorrência: reserva vigente (<c>Pending</c>,
/// <c>Confirmed</c> ou <c>Waitlisted</c>; id + status) ou, sem vigente, o desfecho da reserva mais recente quando foi <c>Rejected</c>/<c>Removed</c>.
/// </summary>
/// <param name="ActiveReservationId">Id da reserva vigente; <c>null</c> sem ela.</param>
/// <param name="ActiveStatus">Status da reserva vigente; <c>null</c> sem ela.</param>
/// <param name="LastOutcome">Só preenchido sem reserva vigente e com a mais recente (por <c>UpdatedAt</c>) em <c>Rejected</c>/<c>Removed</c>; <c>Cancelled</c> e sem reserva dão <c>null</c>.</param>
/// <param name="PaymentStatus">Só preenchido com reserva vigente <c>Confirmed</c> (spec 0028); <c>null</c> nos demais casos. Quem decide se aparece (partida paga, não organizador) é o chamador.</param>
public sealed record MyReservationInfo(
    Guid? ActiveReservationId,
    ActiveReservationStatus? ActiveStatus,
    ReservationOutcome? LastOutcome,
    MyPaymentStatus? PaymentStatus = null);

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para consultar
/// reservas sem referenciar a entidade <c>MatchReservation</c> nem o assembly
/// do módulo Reservations (spec 0010, R10/R13). Implementado por Reservations,
/// registrado em <c>AddReservationsModule()</c>. Só leitura, sem tracking.
/// </summary>
public interface IReservationStatusLookup
{
    /// <summary>
    /// Situação do usuário na ocorrência (reserva ativa e último desfecho), em
    /// uma única consulta.
    /// </summary>
    Task<MyReservationInfo> GetMyReservationAsync(Guid userId, Guid occurrenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Há reserva <c>Confirmed</c> na ocorrência de alguém que não seja
    /// <paramref name="userId"/> (o organizador)? Decide o congelamento da
    /// edição da partida (0006 R8).
    /// </summary>
    Task<bool> HasConfirmedOtherThanAsync(Guid occurrenceId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Das ocorrências informadas, quais têm reserva <c>Confirmed</c> de alguém
    /// que não seja <paramref name="userId"/> (o organizador)? Versão em lote de
    /// <see cref="HasConfirmedOtherThanAsync"/> (edição da série, spec 0014): uma
    /// única consulta, sem tracking, chamada depois da trava das ocorrências.
    /// </summary>
    Task<IReadOnlySet<Guid>> GetOccurrencesWithConfirmedOtherThanAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        Guid userId,
        CancellationToken cancellationToken);
}
