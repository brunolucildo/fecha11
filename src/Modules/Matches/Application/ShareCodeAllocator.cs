using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Sorteio de código de link compartilhável livre (spec 0038), compartilhado
/// entre a criação da partida e a geração de um novo link (R18).
/// </summary>
internal static class ShareCodeAllocator
{
    /// <summary>Tentativas de sorteio de um código livre (e, na troca, de gravação sem colisão).</summary>
    public const int MaxAttempts = 5;

    /// <summary>
    /// Sorteia um código que ainda não existe, com até <see cref="MaxAttempts"/>
    /// tentativas. O índice único de <c>Matches.ShareCode</c> cobre a corrida
    /// entre a checagem e a gravação.
    /// </summary>
    public static async Task<string> GenerateUniqueAsync(DbContext dbContext, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var code = ShareCodeGenerator.Generate();

            if (!await dbContext.Set<Match>().AnyAsync(m => m.ShareCode == code, cancellationToken))
            {
                return code;
            }
        }

        throw new InvalidOperationException(
            $"Não foi possível gerar um código de compartilhamento único em {MaxAttempts} tentativas.");
    }
}
