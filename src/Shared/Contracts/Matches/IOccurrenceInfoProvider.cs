namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Reservations para ler os
/// dados de uma ocorrência necessários a uma solicitação de reserva (spec
/// 0010), sem referenciar as entidades do módulo Matches. Implementado por
/// Matches, registrado em <c>AddMatchesModule()</c>.
/// </summary>
public interface IOccurrenceInfoProvider
{
    /// <summary>
    /// Devolve os dados da ocorrência, ou <c>null</c> quando ela não existe ou
    /// não pertence à partida <paramref name="matchId"/>. Leitura sem
    /// rastreamento e sem trava.
    /// </summary>
    Task<OccurrenceInfo?> GetAsync(Guid matchId, Guid occurrenceId, CancellationToken cancellationToken);

    /// <summary>
    /// Próxima ocorrência aberta da partida (spec 0025): partida e ocorrência ativas e <c>StartsAt</c> no
    /// futuro, a de menor <c>StartsAt</c> (desempate por <c>Id</c>). <c>null</c> quando a partida não existe;
    /// sem nenhuma aberta devolve o organizador e <see cref="NextOpenOccurrence.Occurrence"/> nulo (a checagem de
    /// permissão vem antes de "sem data aberta"). Não considera vagas: uma data lotada continua sendo a próxima.
    /// </summary>
    Task<NextOpenOccurrence?> GetNextOpenAsync(Guid matchId, CancellationToken cancellationToken);
}
