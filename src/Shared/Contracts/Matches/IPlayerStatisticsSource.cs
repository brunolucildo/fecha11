namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Ocorrência jogada (já encerrada e não cancelada) com os dados que as estatísticas agrupam (spec 0022).
/// </summary>
public sealed record PlayedOccurrence(Guid OccurrenceId, Guid MatchId, string SportCategoryId, string CompetitionLevelId);

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Reservations para as estatísticas de jogador
/// (spec 0022, ADR 0026) sem referenciar as entidades de Matches. Implementado por Matches, só leitura.
/// "Encerrada" é <c>EndsAt &lt;= now</c>; "não cancelada" exige ocorrência e partida ativas.
/// </summary>
public interface IPlayerStatisticsSource
{
    /// <summary>Entre as ocorrências informadas, as encerradas e não canceladas (lote, uma consulta).</summary>
    Task<IReadOnlyList<PlayedOccurrence>> GetPlayedAsync(
        IReadOnlyCollection<Guid> occurrenceIds,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Por partida informada, os ids das ocorrências encerradas e não canceladas em ordem de <c>StartsAt</c>
    /// (base da sequência de jogos consecutivos de uma série). Datas canceladas não aparecem.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> GetEndedOccurrencesByMatchAsync(
        IReadOnlyCollection<Guid> matchIds,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>
    /// Partidas do organizador, não canceladas, com ao menos uma ocorrência encerrada e não cancelada.
    /// Independe de reserva (o organizador pode cancelar a própria).
    /// </summary>
    Task<int> CountOrganizedAsync(Guid organizerId, DateTimeOffset now, CancellationToken cancellationToken);
}
