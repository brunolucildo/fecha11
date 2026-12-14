using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Users.Application;

/// <summary>Resultado de trocar/remover a foto de perfil (spec 0034).</summary>
public enum ProfilePhotoOutcome
{
    Updated,
    ProfileNotFound,
    PhotoConflict,
    InvalidImage,
    UnsupportedImageType,
    ImageTooLarge,
    StorageUnavailable,
}

/// <param name="PhotoUrl">URL pública da foto nova; <c>null</c> quando a foto foi removida.</param>
public sealed record ProfilePhotoResult(ProfilePhotoOutcome Outcome, string? PhotoUrl = null);

/// <summary>
/// Regras comuns de trocar a foto (spec 0034): leitura da chave atual (o "valor esperado"
/// do compare-and-set), troca por <c>ExecuteUpdate WHERE PhotoKey = esperado</c> e limpeza
/// do objeto em melhor esforço. Nenhum log daqui inclui chave, URL ou id da foto (PII).
/// </summary>
internal static class ProfilePhotoChange
{
    /// <summary>Validade de cache da foto de perfil: curta, para a remoção valer logo (1 h).</summary>
    public static readonly TimeSpan CacheMaxAge = TimeSpan.FromSeconds(3600);

    /// <summary>Lado da foto salva (512×512).</summary>
    public const int Side = 512;

    /// <summary>Lê a chave atual; <c>null</c> se o perfil não existe.</summary>
    public static async Task<(bool Exists, string? Key)> LoadKeyAsync(
        DbContext dbContext, Guid userId, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .Where(p => p.Id == userId)
            .Select(p => new { p.PhotoKey })
            .ToListAsync(cancellationToken);

        return rows.Count == 0 ? (false, null) : (true, rows[0].PhotoKey);
    }

    /// <summary><c>false</c> = outra requisição mudou a foto no meio (ou o perfil sumiu).</summary>
    public static async Task<bool> TrySwapAsync(
        DbContext dbContext, Guid userId, string? expectedKey, string? newKey, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<UserProfile>()
            .Where(p => p.Id == userId && p.PhotoKey == expectedKey)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.PhotoKey, newKey), cancellationToken);

        return rows == 1;
    }

    /// <summary>Apaga um objeto sem nunca propagar falha; só o tipo da falha vai ao log, nunca a chave.</summary>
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
        catch (ImageStorageUnavailableException)
        {
            logger.LogWarning("Não foi possível apagar um objeto de foto de perfil; ele ficará órfão no storage.");
        }
    }

    public static string NewObjectKey() => $"avatars/{Guid.NewGuid():N}.jpg";
}
