using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Lock em lote das ocorrências de uma partida (spec 0014, ADR 0017), interno de
/// Matches: o contrato público <c>IOccurrenceSeatGate</c> continua travando uma
/// ocorrência por vez. Regras: é o primeiro passo da transação; o
/// <c>UPDATE "Matches"</c> só acontece depois de todos os locks; nenhum caminho
/// de uma trava só trava uma segunda ocorrência (ordem total por <c>Id</c>, sem
/// ciclo de espera).
/// </summary>
internal static class MatchOccurrenceLocking
{
    /// <summary>
    /// Trava (<c>FOR NO KEY UPDATE</c>) todas as ocorrências da partida, em ordem
    /// de <c>Id</c>, na transação corrente do <see cref="DbContext"/>, e devolve
    /// os ids travados. Exige transação aberta; sem <c>JOIN</c>, para o lock
    /// cobrir só as linhas de ocorrência.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> LockMatchOccurrencesAsync(
        this DbContext dbContext,
        Guid matchId,
        CancellationToken cancellationToken) =>
        await dbContext.Database
            .SqlQuery<Guid>($"""
                SELECT o."Id" AS "Value"
                FROM "MatchOccurrences" o
                WHERE o."MatchId" = {matchId}
                ORDER BY o."Id"
                FOR NO KEY UPDATE
                """)
            .ToListAsync(cancellationToken);
}
