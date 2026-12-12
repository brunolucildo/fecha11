using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Remove a capa e volta ao fallback da marca (R6, R7; spec 0015). Mesmas
/// checagens e mesma troca por compare-and-set de <see cref="UploadMatchImageUseCase"/>;
/// idempotente quando a partida já está sem capa.
/// </summary>
public sealed class RemoveMatchImageUseCase(
    DbContext dbContext,
    IImageStorage storage,
    TimeProvider timeProvider,
    ILogger<RemoveMatchImageUseCase> logger)
{
    public async Task<MatchCoverResult> ExecuteAsync(Guid matchId, Guid organizerId, CancellationToken cancellationToken)
    {
        var (failure, snapshot) = await MatchCoverChange.LoadAsync(dbContext, timeProvider, matchId, organizerId, cancellationToken);
        if (failure is { } outcome)
        {
            return new MatchCoverResult(outcome);
        }

        if (snapshot!.Source == MatchCoverImageSource.None)
        {
            return new MatchCoverResult(MatchCoverOutcome.Updated, MatchCoverImageSource.None, MatchCoverImage.FallbackUrl);
        }

        var swapped = await MatchCoverChange.TrySwapAsync(
            dbContext, matchId, snapshot, MatchCoverImageSource.None, null, null, cancellationToken);
        if (!swapped)
        {
            return new MatchCoverResult(MatchCoverOutcome.CoverConflict);
        }

        if (snapshot.Source == MatchCoverImageSource.Upload)
        {
            await MatchCoverChange.TryDeleteAsync(storage, logger, snapshot.Key);
        }

        return new MatchCoverResult(MatchCoverOutcome.Updated, MatchCoverImageSource.None, MatchCoverImage.FallbackUrl);
    }
}
