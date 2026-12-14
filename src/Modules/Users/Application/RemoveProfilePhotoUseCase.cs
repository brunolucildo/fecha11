using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Remove a foto do perfil (R5, R8; spec 0034): zera <c>PhotoKey</c> por compare-and-set e
/// apaga o objeto em melhor esforço. Idempotente (sem foto = sucesso). É também a operação
/// interna reutilizável da futura exclusão de conta (<see cref="ExecuteAsync"/>): se outra
/// requisição trocar a foto no meio, repete a leitura algumas vezes antes de desistir.
/// </summary>
public sealed class RemoveProfilePhotoUseCase(
    DbContext dbContext,
    IImageStorage storage,
    ILogger<RemoveProfilePhotoUseCase> logger)
{
    private const int MaxAttempts = 3;

    public async Task<ProfilePhotoResult> ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var (exists, currentKey) = await ProfilePhotoChange.LoadKeyAsync(dbContext, userId, cancellationToken);
            if (!exists)
            {
                return new ProfilePhotoResult(ProfilePhotoOutcome.ProfileNotFound);
            }

            if (currentKey is null)
            {
                return new ProfilePhotoResult(ProfilePhotoOutcome.Updated);
            }

            if (await ProfilePhotoChange.TrySwapAsync(dbContext, userId, currentKey, null, cancellationToken))
            {
                await ProfilePhotoChange.TryDeleteAsync(storage, logger, currentKey);
                return new ProfilePhotoResult(ProfilePhotoOutcome.Updated);
            }
        }

        return new ProfilePhotoResult(ProfilePhotoOutcome.PhotoConflict);
    }
}
