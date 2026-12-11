namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Reservations para montar
/// "Minhas Partidas" (spec 0012) sem referenciar as entidades do módulo
/// Matches. Implementado por Matches, registrado em <c>AddMatchesModule()</c>.
/// </summary>
public interface IOccurrenceSummaryLookup
{
    /// <summary>
    /// Resumos das ocorrências pedidas, numa única consulta por lote, sem
    /// rastreamento. Ids inexistentes simplesmente não aparecem no dicionário.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, OccurrenceSummary>> GetAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        CancellationToken cancellationToken);
}
