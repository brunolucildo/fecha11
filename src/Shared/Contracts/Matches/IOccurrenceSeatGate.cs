namespace Fecha11.Shared.Contracts.Matches;

/// <summary>Resultado de <see cref="IOccurrenceSeatGate.TryConsumeAsync"/>.</summary>
public enum SeatGateResult
{
    /// <summary>Uma vaga foi consumida (<c>ConfirmedCount</c> incrementado).</summary>
    Granted,

    /// <summary>A ocorrência está ativa e futura, mas lotada.</summary>
    Full,

    /// <summary>Partida/ocorrência cancelada ou já iniciada.</summary>
    Closed,

    /// <summary>A ocorrência não existe.</summary>
    NotFound,
}

/// <summary>
/// Contrato público (ADR 0003/0008) pelo qual o módulo Reservations consome a
/// capacidade de uma ocorrência (spec 0010, D1/D2/D5). Único caminho que
/// altera <c>ConfirmedCount</c> depois da criação. Ambas as operações rodam na
/// transação corrente do <c>DbContext</c> compartilhado: quem chama abre e
/// confirma a transação. Implementado por Matches. A trava (<c>LockOccurrenceAsync</c>)
/// também serializa os envios do chat da ocorrência (spec 0026, ADR 0030), usado pelo módulo Chat.
/// </summary>
public interface IOccurrenceSeatGate
{
    /// <summary>
    /// Trava a linha da ocorrência (<c>FOR NO KEY UPDATE</c>) e devolve os
    /// dados lidos <b>sob a trava</b>, ou <c>null</c> quando a ocorrência não
    /// existe ou não pertence à partida. Exige transação aberta.
    /// </summary>
    Task<OccurrenceInfo?> LockOccurrenceAsync(Guid matchId, Guid occurrenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Consome uma vaga com um <c>UPDATE</c> condicional atômico
    /// (<c>ConfirmedCount + ExternalConfirmedCount &lt; TotalCapacity</c>, partida e ocorrência ativas,
    /// início no futuro). Exige transação aberta.
    /// </summary>
    Task<SeatGateResult> TryConsumeAsync(Guid occurrenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Devolve uma vaga (<c>ConfirmedCount</c> − 1, só se &gt; 0) e informa se
    /// houve linha afetada. Exige transação aberta e o lock da ocorrência já
    /// obtido por <see cref="LockOccurrenceAsync"/>. Não repete as condições de
    /// abertura (partida ativa, início futuro): quem decide isso, sob o lock, é
    /// o chamador. <c>false</c> indica divergência (contador já em 0) e deve
    /// desfazer a transação.
    /// </summary>
    Task<bool> ReleaseAsync(Guid occurrenceId, CancellationToken cancellationToken);
}
