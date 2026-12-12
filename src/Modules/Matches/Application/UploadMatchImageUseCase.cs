using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Upload de capa própria (R1, R2, R5, R7; spec 0015). Ordem: <c>404 → 403 → 409</c>
/// antes de ler o corpo (o arquivo só é lido, validado e processado por quem pode
/// mesmo trocar a capa); depois regrava a imagem (<see cref="IImageSanitizer"/>),
/// grava no storage com chave nova, troca a coluna por compare-and-set e só então
/// apaga o objeto antigo. Falha do storage ou do banco nunca muda a capa anterior e
/// nunca deixa o objeto novo órfão (best-effort).
/// </summary>
public sealed class UploadMatchImageUseCase(
    DbContext dbContext,
    IImageStorage storage,
    IImageSanitizer sanitizer,
    CoverImageUrlBuilder urlBuilder,
    TimeProvider timeProvider,
    ILogger<UploadMatchImageUseCase> logger)
{
    /// <param name="readContent">Lê o arquivo do corpo; chamado só depois das checagens de dono e estado. <c>null</c> = nenhum arquivo.</param>
    public async Task<MatchCoverResult> ExecuteAsync(
        Guid matchId,
        Guid organizerId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>?>> readContent,
        CancellationToken cancellationToken)
    {
        var (failure, snapshot) = await MatchCoverChange.LoadAsync(dbContext, timeProvider, matchId, organizerId, cancellationToken);
        if (failure is { } outcome)
        {
            return new MatchCoverResult(outcome);
        }

        var content = await readContent(cancellationToken);
        if (content is not { Length: > 0 } bytes)
        {
            return new MatchCoverResult(MatchCoverOutcome.InvalidImage);
        }

        var sanitized = await sanitizer.SanitizeAsync(bytes, cancellationToken);
        if (sanitized.Image is not { } image)
        {
            return new MatchCoverResult(sanitized.Rejection switch
            {
                ImageRejection.TooLarge => MatchCoverOutcome.ImageTooLarge,
                ImageRejection.UnsupportedType => MatchCoverOutcome.UnsupportedImageType,
                _ => MatchCoverOutcome.InvalidImage,
            });
        }

        var newKey = MatchCoverChange.NewObjectKey(matchId);
        try
        {
            await storage.PutAsync(newKey, image.Content, image.ContentType, cancellationToken);
        }
        catch (ImageStorageUnavailableException ex)
        {
            logger.LogWarning(ex, "Falha ao gravar a capa da partida {MatchId} no storage.", matchId);
            return new MatchCoverResult(MatchCoverOutcome.StorageUnavailable);
        }

        bool swapped;
        try
        {
            swapped = await MatchCoverChange.TrySwapAsync(
                dbContext, matchId, snapshot!, MatchCoverImageSource.Upload, newKey, null, cancellationToken);
        }
        catch
        {
            await MatchCoverChange.TryDeleteAsync(storage, logger, newKey);
            throw;
        }

        if (!swapped)
        {
            await MatchCoverChange.TryDeleteAsync(storage, logger, newKey);
            return new MatchCoverResult(MatchCoverOutcome.CoverConflict);
        }

        if (snapshot!.Source == MatchCoverImageSource.Upload)
        {
            await MatchCoverChange.TryDeleteAsync(storage, logger, snapshot.Key);
        }

        return new MatchCoverResult(
            MatchCoverOutcome.Updated,
            MatchCoverImageSource.Upload,
            urlBuilder.Build(MatchCoverImageSource.Upload, newKey));
    }
}
