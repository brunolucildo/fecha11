namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>Status de uma reserva ativa (que ocupa a vaga ou a pede), como o módulo Matches precisa enxergar.</summary>
public enum ActiveReservationStatus
{
    Pending,
    Confirmed,
}

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para consultar
/// reservas sem referenciar a entidade <c>MatchReservation</c> nem o assembly
/// do módulo Reservations (spec 0010, R10/R13). Implementado por Reservations,
/// registrado em <c>AddReservationsModule()</c>. Só leitura, sem tracking.
/// </summary>
public interface IReservationStatusLookup
{
    /// <summary>
    /// Status da reserva ativa (<c>Pending</c> ou <c>Confirmed</c>) do usuário
    /// na ocorrência, ou <c>null</c> quando não há reserva ativa.
    /// </summary>
    Task<ActiveReservationStatus?> GetStatusAsync(Guid userId, Guid occurrenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Há reserva <c>Confirmed</c> na ocorrência de alguém que não seja
    /// <paramref name="userId"/> (o organizador)? Decide o congelamento da
    /// edição da partida (0006 R8).
    /// </summary>
    Task<bool> HasConfirmedOtherThanAsync(Guid occurrenceId, Guid userId, CancellationToken cancellationToken);
}
