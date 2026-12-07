namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para criar a
/// reserva <c>Confirmed</c> do organizador junto com a ocorrência (spec 0010,
/// R12/D4), sem referenciar a entidade <c>MatchReservation</c> nem o assembly
/// do módulo Reservations. Implementado por Reservations, registrado em
/// <c>AddReservationsModule()</c>.
/// </summary>
public interface IOrganizerReservationInitializer
{
    /// <summary>
    /// Adiciona ao <c>DbContext</c> compartilhado a reserva <c>Confirmed</c> do
    /// organizador na ocorrência, <b>sem salvar</b>: quem chama grava tudo na
    /// mesma <c>SaveChangesAsync</c> (criação da partida).
    /// </summary>
    void Add(Guid occurrenceId, Guid organizerId);
}
