using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado possível de <see cref="RegenerateShareCodeUseCase"/> (spec 0038, R18).</summary>
public enum RegenerateShareCodeOutcome
{
    Regenerated,
    NotFound,
    Forbidden,
    MatchCancelled,
}

/// <summary>Dados de entrada — <c>OrganizerId</c> sempre do claim do JWT.</summary>
public sealed record RegenerateShareCodeInput(Guid MatchId, Guid OrganizerId);

/// <summary>Resultado de <see cref="RegenerateShareCodeUseCase.ExecuteAsync"/>.</summary>
public sealed class RegenerateShareCodeResult
{
    private RegenerateShareCodeResult(RegenerateShareCodeOutcome outcome, string? shareCode)
    {
        Outcome = outcome;
        ShareCode = shareCode;
    }

    public RegenerateShareCodeOutcome Outcome { get; }

    /// <summary>Código novo; só em <see cref="RegenerateShareCodeOutcome.Regenerated"/>.</summary>
    public string? ShareCode { get; }

    public static RegenerateShareCodeResult Regenerated(string shareCode) =>
        new(RegenerateShareCodeOutcome.Regenerated, shareCode);

    public static RegenerateShareCodeResult NotFound() => new(RegenerateShareCodeOutcome.NotFound, null);

    public static RegenerateShareCodeResult Forbidden() => new(RegenerateShareCodeOutcome.Forbidden, null);

    public static RegenerateShareCodeResult MatchCancelled() => new(RegenerateShareCodeOutcome.MatchCancelled, null);
}

/// <summary>
/// Gera um novo código de link compartilhável para a partida (spec 0038, R18):
/// só o organizador, partida não cancelada. Troca apenas <c>ShareCode</c> numa
/// única gravação; o código antigo deixa de existir. Colisão no índice único
/// (corrida entre a checagem e a gravação) sorteia outro código, dentro do
/// limite de <see cref="ShareCodeAllocator.MaxAttempts"/> tentativas.
/// </summary>
public sealed class RegenerateShareCodeUseCase(DbContext dbContext)
{
    public async Task<RegenerateShareCodeResult> ExecuteAsync(
        RegenerateShareCodeInput input,
        CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>().FirstOrDefaultAsync(m => m.Id == input.MatchId, cancellationToken);
        if (match is null)
        {
            return RegenerateShareCodeResult.NotFound();
        }

        if (match.OrganizerId != input.OrganizerId)
        {
            return RegenerateShareCodeResult.Forbidden();
        }

        if (match.Status == MatchStatus.Cancelled)
        {
            return RegenerateShareCodeResult.MatchCancelled();
        }

        for (var attempt = 1; ; attempt++)
        {
            match.ShareCode = await ShareCodeAllocator.GenerateUniqueAsync(dbContext, cancellationToken);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return RegenerateShareCodeResult.Regenerated(match.ShareCode);
            }
            catch (DbUpdateException exception)
                when (attempt < ShareCodeAllocator.MaxAttempts
                    && exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Outro INSERT/UPDATE tomou o código entre a checagem e a gravação: sorteia de novo.
            }
        }
    }
}
