using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Resultado de trocar/remover a capa (spec 0015).</summary>
public enum MatchCoverOutcome
{
    Updated,
    NotFound,
    Forbidden,
    MatchCancelled,
    MatchEnded,
    CoverConflict,
    InvalidImage,
    UnsupportedImageType,
    ImageTooLarge,
    StorageUnavailable,
}

public sealed record MatchCoverResult(MatchCoverOutcome Outcome, MatchCoverImageSource Source = MatchCoverImageSource.None, string? CoverImageUrl = null);

/// <summary>Estado da capa lido antes da troca; é o "valor esperado" do compare-and-set.</summary>
public sealed record MatchCoverSnapshot(MatchCoverImageSource Source, string? Key, string? PlaceId, bool PlaceImageUsed = false);

/// <summary>
/// Regras comuns de trocar a capa (spec 0015, plano D8/D9): checagens na ordem
/// <c>404 → 403 → 409</c> (a mesma de <c>UpdateMatch</c>), troca por
/// compare-and-set (a coluna só muda se ainda for o valor lido) e limpeza do
/// objeto antigo <b>depois</b> do commit. Participantes confirmados <b>não</b>
/// bloqueiam a troca (decisão do Bruno); partida cancelada ou encerrada, sim.
/// </summary>
internal static class MatchCoverChange
{
    /// <summary>Lê a partida e valida dono e estado; devolve o snapshot da capa atual.</summary>
    public static async Task<(MatchCoverOutcome? Failure, MatchCoverSnapshot? Snapshot)> LoadAsync(
        DbContext dbContext,
        TimeProvider timeProvider,
        Guid matchId,
        Guid organizerId,
        CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.Id == matchId)
            .Select(m => new { m.OrganizerId, m.Status, m.CoverImageSource, m.CoverImageKey, m.CoverPlaceId, m.PlaceImageUsed })
            .FirstOrDefaultAsync(cancellationToken);

        if (match is null)
        {
            return (MatchCoverOutcome.NotFound, null);
        }

        if (match.OrganizerId != organizerId)
        {
            return (MatchCoverOutcome.Forbidden, null);
        }

        if (match.Status == MatchStatus.Cancelled)
        {
            return (MatchCoverOutcome.MatchCancelled, null);
        }

        // Encerrada: nenhuma ocorrência ativa que ainda não terminou.
        var now = timeProvider.GetUtcNow();
        var hasUpcoming = await dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .AnyAsync(o => o.MatchId == matchId && o.Status == MatchOccurrenceStatus.Active && o.EndsAt > now, cancellationToken);
        if (!hasUpcoming)
        {
            return (MatchCoverOutcome.MatchEnded, null);
        }

        return (null, new MatchCoverSnapshot(match.CoverImageSource, match.CoverImageKey, match.CoverPlaceId, match.PlaceImageUsed));
    }

    /// <summary>
    /// <c>UPDATE ... WHERE</c> a capa ainda é a lida (e a partida segue ativa). <c>false</c>
    /// = outra requisição mudou a capa (ou cancelou a partida) no meio.
    /// </summary>
    public static async Task<bool> TrySwapAsync(
        DbContext dbContext,
        Guid matchId,
        MatchCoverSnapshot expected,
        MatchCoverImageSource newSource,
        string? newKey,
        string? newPlaceId,
        CancellationToken cancellationToken,
        bool consumePlaceImageRight = false)
    {
        var expectedSource = expected.Source;
        var expectedKey = expected.Key;
        var expectedPlaceId = expected.PlaceId;

        var rows = await dbContext.Set<Match>()
            .Where(m => m.Id == matchId
                && m.Status != MatchStatus.Cancelled
                && m.CoverImageSource == expectedSource
                && m.CoverImageKey == expectedKey
                && m.CoverPlaceId == expectedPlaceId
                && (!consumePlaceImageRight || !m.PlaceImageUsed))
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(m => m.CoverImageSource, newSource)
                    .SetProperty(m => m.CoverImageKey, newKey)
                    .SetProperty(m => m.CoverPlaceId, newPlaceId)
                    .SetProperty(m => m.PlaceImageUsed, m => consumePlaceImageRight || m.PlaceImageUsed),
                cancellationToken);

        return rows == 1;
    }

    /// <summary>Apaga um objeto do storage sem nunca propagar falha (só log): objeto órfão é aceito (plano, riscos).</summary>
    public static async Task TryDeleteAsync(IImageStorage storage, ILogger logger, string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (ImageStorageUnavailableException ex)
        {
            logger.LogWarning(ex, "Não foi possível apagar o objeto de capa {ObjectKey}; ele ficará órfão no storage.", key);
        }
    }

    public static string NewObjectKey(Guid matchId) => $"matches/{matchId:N}/{Guid.NewGuid():N}.jpg";
}
