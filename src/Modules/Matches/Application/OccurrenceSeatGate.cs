using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Implementação de <see cref="IOccurrenceSeatGate"/> (spec 0010, D2/D5): a
/// trava de capacidade. Roda na transação corrente do <see cref="DbContext"/>
/// compartilhado — o SQL cru entra sozinho na transação aberta por quem chama
/// (<c>RequestReservationUseCase</c>).
/// </summary>
public sealed class OccurrenceSeatGate(
    DbContext dbContext,
    OccurrenceInfoProvider occurrenceInfoProvider,
    TimeProvider timeProvider) : IOccurrenceSeatGate
{
    public async Task<OccurrenceInfo?> LockOccurrenceAsync(
        Guid matchId,
        Guid occurrenceId,
        CancellationToken cancellationToken)
    {
        // `FOR NO KEY UPDATE OF o` trava só a linha da ocorrência (não a da
        // partida) e serializa contra edição, cancelamento e outras reservas
        // da mesma ocorrência. O resultado é materializado antes de seguir
        // (sem composição LINQ por cima do SQL cru). A coluna chama "Value"
        // por exigência de `SqlQuery<Guid>`.
        var locked = await dbContext.Database
            .SqlQuery<Guid>($"""
                SELECT o."Id" AS "Value"
                FROM "MatchOccurrences" o
                JOIN "Matches" m ON m."Id" = o."MatchId"
                WHERE o."Id" = {occurrenceId} AND m."Id" = {matchId}
                FOR NO KEY UPDATE OF o
                """)
            .ToListAsync(cancellationToken);

        if (locked.Count == 0)
        {
            return null;
        }

        // Releitura depois da trava: em READ COMMITTED cada comando enxerga o
        // que já foi confirmado, então estes dados não são mais velhos que a trava.
        return await occurrenceInfoProvider.GetAsync(matchId, occurrenceId, cancellationToken);
    }

    public async Task<bool> ReleaseAsync(Guid occurrenceId, CancellationToken cancellationToken)
    {
        // Sem condições de abertura: cancelar/remover é decidido pelo caso de
        // uso sob o lock. O `> 0` evita violar o CHECK; 0 linhas = divergência.
        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "MatchOccurrences"
            SET "ConfirmedCount" = "ConfirmedCount" - 1
            WHERE "Id" = {occurrenceId} AND "ConfirmedCount" > 0
            """,
            cancellationToken);

        return affected == 1;
    }

    public async Task<SeatGateResult> TryConsumeAsync(Guid occurrenceId, CancellationToken cancellationToken)
    {
        // Status de Match/MatchOccurrence é gravado como int (sem conversão):
        // o valor entra como parâmetro, nunca como literal. "Agora" vem do
        // TimeProvider (testável), não de now().
        var activeStatus = (int)MatchOccurrenceStatus.Active;
        var activeMatchStatus = (int)MatchStatus.Active;
        var now = timeProvider.GetUtcNow();

        var affected = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "MatchOccurrences" o
            SET "ConfirmedCount" = o."ConfirmedCount" + 1
            FROM "Matches" m
            WHERE o."Id" = {occurrenceId}
              AND m."Id" = o."MatchId"
              AND o."ConfirmedCount" + o."ExternalConfirmedCount" < o."TotalCapacity"
              AND o."Status" = {activeStatus}
              AND m."Status" = {activeMatchStatus}
              AND o."StartsAt" > {now}
            """,
            cancellationToken);

        if (affected == 1)
        {
            return SeatGateResult.Granted;
        }

        var state = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.Id == occurrenceId)
            .Join(
                dbContext.Set<Match>().AsNoTracking(),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new
                {
                    MatchStatus = match.Status,
                    OccurrenceStatus = occurrence.Status,
                    occurrence.StartsAt,
                })
            .FirstOrDefaultAsync(cancellationToken);

        if (state is null)
        {
            return SeatGateResult.NotFound;
        }

        var isOpen = state.MatchStatus == MatchStatus.Active
            && state.OccurrenceStatus == MatchOccurrenceStatus.Active
            && state.StartsAt > now;

        return isOpen ? SeatGateResult.Full : SeatGateResult.Closed;
    }
}
