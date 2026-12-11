namespace Fecha11.Shared.Contracts.Matches;

/// <summary>Ocorrência ativa com o horário de início, para o lembrete de partida.</summary>
public sealed record OccurrenceScheduleItem(Guid OccurrenceId, Guid MatchId, DateTimeOffset StartsAt);

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Notifications para achar
/// as ocorrências que começam numa janela, sem referenciar o módulo Matches
/// (spec 0018, R7). Implementado por Matches, registrado em
/// <c>AddMatchesModule()</c>. Só leitura, sem tracking.
/// </summary>
public interface IOccurrenceScheduleLookup
{
    /// <summary>
    /// Ocorrências <c>Active</c> de partidas <c>Active</c> com
    /// <c>fromUtc &lt; StartsAt &lt;= toUtc</c>.
    /// </summary>
    Task<IReadOnlyList<OccurrenceScheduleItem>> GetStartingBetweenAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken);
}
