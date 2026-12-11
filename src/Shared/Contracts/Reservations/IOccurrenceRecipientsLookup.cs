namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>Reserva vigente de um usuário numa ocorrência, para notificá-lo.</summary>
public sealed record OccurrenceRecipient(Guid OccurrenceId, Guid UserId, ActiveReservationStatus Status);

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para saber quem
/// tem reserva nas ocorrências, sem referenciar a entidade
/// <c>MatchReservation</c> (spec 0018). Implementado por Reservations,
/// registrado em <c>AddReservationsModule()</c>. Só leitura, sem tracking.
/// </summary>
public interface IOccurrenceRecipientsLookup
{
    /// <summary>
    /// Usuários com reserva nos status pedidos, em uma única consulta em lote.
    /// Não exclui o organizador: quem chama filtra. Chamar sob a trava das
    /// ocorrências quando a decisão exigir lista exata (ADR 0014).
    /// </summary>
    Task<IReadOnlyList<OccurrenceRecipient>> GetRecipientsAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        IReadOnlyCollection<ActiveReservationStatus> statuses,
        CancellationToken cancellationToken);
}
