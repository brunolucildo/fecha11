using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>
/// Caso de uso de <c>POST /api/v1/auth/logout</c> (R5 — spec 0003). Sempre
/// idempotente (ADR 0009, mesmo princípio de R9 da spec 0002): nunca lança,
/// nunca devolve erro — o controller sempre responde 200 independente do
/// resultado interno. Revoga só o token apresentado, nunca a família inteira
/// (logout é uma ação legítima do próprio usuário, diferente do reuso
/// suspeito tratado por <c>RefreshSessionUseCase</c>).
/// </summary>
public sealed class LogoutUseCase(DbContext dbContext, RefreshTokenRotationCache rotationCache)
{
    public async Task ExecuteAsync(string? refreshTokenPlainText, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshTokenPlainText))
        {
            // Cookie ausente — nada a fazer, idempotente.
            return;
        }

        var hash = RefreshTokenHasher.Hash(refreshTokenPlainText);

        // Atualização condicional: token não encontrado ou já revogado não
        // afeta nenhuma linha — idempotente por construção, sem precisar de
        // uma leitura prévia nem de tratar "0 linhas" como erro.
        var affected = await dbContext.Set<RefreshToken>()
            .Where(refreshToken => refreshToken.TokenHash == hash && refreshToken.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(refreshToken => refreshToken.RevokedAt, DateTimeOffset.UtcNow),
                cancellationToken);

        if (affected > 0)
        {
            // Achado do Advisor (revisão final, I5): sem isto, apresentar o
            // mesmo token dentro dos 30s seguintes a este logout encontraria
            // o cache de graça ainda vivo em RefreshSessionUseCase e
            // devolveria a resposta cacheada, ignorando que o usuário acabou
            // de encerrar a sessão. Token já revogado antes (logout
            // idempotente) não mexe no cache — nada mudou de verdade.
            rotationCache.Invalidate(hash);
        }
    }
}
