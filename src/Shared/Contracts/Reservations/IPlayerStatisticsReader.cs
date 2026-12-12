namespace Fecha11.Shared.Contracts.Reservations;

/// <summary>Números das estatísticas de jogador (spec 0022) de que os emblemas (spec 0023) precisam.</summary>
/// <param name="TotalPlayed">Jogos (ocorrências) encerrados e não cancelados com reserva <c>Confirmed</c>.</param>
/// <param name="Organized">Partidas organizadas com ao menos uma ocorrência realizada.</param>
/// <param name="LongestStreak">Maior sequência de jogos consecutivos da mesma série.</param>
public sealed record PlayerStatisticsSnapshot(int TotalPlayed, int Organized, int LongestStreak);

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Achievements para ler as estatísticas do usuário sem
/// referenciar Reservations (spec 0023). Implementado por Reservations em cima do mesmo cálculo da spec 0022.
/// </summary>
public interface IPlayerStatisticsReader
{
    Task<PlayerStatisticsSnapshot> GetAsync(Guid userId, CancellationToken cancellationToken);
}
