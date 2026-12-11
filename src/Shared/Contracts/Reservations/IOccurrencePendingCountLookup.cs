namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para exibir a
/// contagem de pedidos pendentes em "Minhas Organizadas" (spec 0012) sem
/// referenciar as entidades de Reservations. Implementado por Reservations,
/// registrado em <c>AddReservationsModule()</c>.
/// </summary>
public interface IOccurrencePendingCountLookup
{
    /// <summary>
    /// Reservas <c>Pending</c> por ocorrência, numa única consulta agrupada, sem
    /// rastreamento. Ocorrências sem pendentes não aparecem no dicionário.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, int>> GetPendingCountsAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        CancellationToken cancellationToken);
}
