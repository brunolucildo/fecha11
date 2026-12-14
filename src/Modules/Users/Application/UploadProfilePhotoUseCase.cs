using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Upload da foto do próprio perfil (R1, R2, R4, R5, R7; spec 0034). Ordem: perfil existe →
/// só então lê o corpo (por delegate) → recorta/regrava 512×512 sem EXIF
/// (<see cref="IImageSanitizer.SanitizeSquareAsync"/>) → grava no storage com chave nova
/// <c>avatars/{guid}.jpg</c> e cache curto → troca a coluna por compare-and-set → apaga o
/// objeto antigo. Falha do storage ou do banco nunca muda a foto anterior nem deixa o
/// objeto novo órfão (melhor esforço). Nada aqui loga chave, URL ou id da foto.
/// </summary>
public sealed class UploadProfilePhotoUseCase(
    DbContext dbContext,
    IImageStorage storage,
    IImageSanitizer sanitizer,
    UserPhotoUrlBuilder urlBuilder,
    ILogger<UploadProfilePhotoUseCase> logger)
{
    /// <param name="readContent">Lê o arquivo do corpo; chamado só depois de confirmar o perfil. <c>null</c> = nenhum arquivo.</param>
    public async Task<ProfilePhotoResult> ExecuteAsync(
        Guid userId,
        Func<CancellationToken, Task<ReadOnlyMemory<byte>?>> readContent,
        CancellationToken cancellationToken)
    {
        var (exists, currentKey) = await ProfilePhotoChange.LoadKeyAsync(dbContext, userId, cancellationToken);
        if (!exists)
        {
            return new ProfilePhotoResult(ProfilePhotoOutcome.ProfileNotFound);
        }

        var content = await readContent(cancellationToken);
        if (content is not { Length: > 0 } bytes)
        {
            return new ProfilePhotoResult(ProfilePhotoOutcome.InvalidImage);
        }

        var sanitized = await sanitizer.SanitizeSquareAsync(bytes, ProfilePhotoChange.Side, cancellationToken);
        if (sanitized.Image is not { } image)
        {
            return new ProfilePhotoResult(sanitized.Rejection switch
            {
                ImageRejection.TooLarge => ProfilePhotoOutcome.ImageTooLarge,
                ImageRejection.UnsupportedType => ProfilePhotoOutcome.UnsupportedImageType,
                _ => ProfilePhotoOutcome.InvalidImage,
            });
        }

        var newKey = ProfilePhotoChange.NewObjectKey();
        try
        {
            await storage.PutAsync(newKey, image.Content, image.ContentType, cancellationToken, ProfilePhotoChange.CacheMaxAge);
        }
        catch (ImageStorageUnavailableException)
        {
            logger.LogWarning("Falha ao gravar a foto de perfil no storage.");
            return new ProfilePhotoResult(ProfilePhotoOutcome.StorageUnavailable);
        }
        catch (OperationCanceledException)
        {
            // O cliente abortou durante a gravação: o objeto pode ter sido gravado; apaga em melhor esforço.
            await ProfilePhotoChange.TryDeleteAsync(storage, logger, newKey);
            throw;
        }

        // Depois que o objeto novo existe, a troca e a limpeza terminam mesmo se o cliente abortar.
        bool swapped;
        try
        {
            swapped = await ProfilePhotoChange.TrySwapAsync(dbContext, userId, currentKey, newKey, CancellationToken.None);
        }
        catch
        {
            await ProfilePhotoChange.TryDeleteAsync(storage, logger, newKey);
            throw;
        }

        if (!swapped)
        {
            await ProfilePhotoChange.TryDeleteAsync(storage, logger, newKey);
            return new ProfilePhotoResult(ProfilePhotoOutcome.PhotoConflict);
        }

        await ProfilePhotoChange.TryDeleteAsync(storage, logger, currentKey);

        return new ProfilePhotoResult(ProfilePhotoOutcome.Updated, urlBuilder.Build(newKey));
    }
}
