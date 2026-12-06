using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Revogação em massa de refresh tokens por usuário (R7 — spec 0004),
/// compartilhada pelos dois casos de uso que invalidam sessões ao trocar a
/// senha: <c>ResetPasswordUseCase</c> (revoga tudo, <c>exceptFamilyId: null</c>)
/// e <c>ChangePasswordUseCase</c> (revoga tudo, exceto a família da sessão
/// atual).
///
/// Desenho exigido pelo plano (3 passadas do Advisor, achado B1 + duas
/// correções subsequentes) — ver `.plans/0004-password-recovery-change-plan.md`,
/// seção "Troca autenticada (change-password): revoga tudo, exceto a sessão
/// atual", subseção do helper compartilhado. Não simplificar os dois passos
/// abaixo: a ordem e os filtros exatos fecham uma corrida sutil com
/// <c>RefreshSessionUseCase</c> (rotação em andamento) e uma lacuna no cache
/// de graça (<see cref="RefreshTokenRotationCache"/>).
///
/// Scoped: depende de <see cref="DbContext"/> (Scoped) e de
/// <see cref="RefreshTokenRotationCache"/> (Singleton, mas sem problema de
/// captive dependency — é a dependência Scoped quem manda o ciclo de vida
/// aqui).
/// </summary>
public sealed class RefreshTokenRevoker(DbContext dbContext, RefreshTokenRotationCache rotationCache)
{
    public async Task RevokeAllForUserAsync(Guid userId, Guid? exceptFamilyId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        // Passo 1: lista as FamilyId distintas do usuário com pelo menos uma
        // linha não expirada — leitura simples, fora de qualquer lock, só
        // para saber quais famílias existem. Projeção pura (sem
        // AsNoTracking/entidade materializada): o EF Core não rastreia um
        // resultado de `Select` para um tipo anônimo/escalar, então não há
        // risco de o passo 2 reaproveitar uma entidade desatualizada daqui.
        //
        // Filtra só por ExpiresAt > now, NUNCA por RevokedAt == null: o filho
        // de uma rotação em andamento (RefreshSessionUseCase) herda o
        // ExpiresAt da linha antiga, então a família nunca desaparece da
        // lista durante a janela de rotação, mesmo no instante em que a linha
        // antiga já foi marcada como revogada mas o filho ainda não foi
        // inserido (as duas operações do RefreshSessionUseCase acontecem em
        // momentos diferentes, ainda dentro do lock da própria família).
        var familyIdsQuery = dbContext.Set<RefreshToken>()
            .Where(refreshToken => refreshToken.UserId == userId && refreshToken.ExpiresAt > now);

        if (exceptFamilyId is Guid familyToKeep)
        {
            familyIdsQuery = familyIdsQuery.Where(refreshToken => refreshToken.FamilyId != familyToKeep);
        }

        var familyIds = await familyIdsQuery
            .Select(refreshToken => refreshToken.FamilyId)
            .Distinct()
            .ToListAsync(cancellationToken);

        // Passo 2: uma família de cada vez, nunca dois locks ao mesmo tempo —
        // sem risco de deadlock, e serializado contra qualquer rotação em
        // andamento da mesma família (RefreshSessionUseCase usa o mesmo lock).
        foreach (var familyId in familyIds)
        {
            using var rotationLock = await rotationCache.AcquireRotationLockAsync(familyId.ToString());

            // Lido FRESCO do banco, dentro do lock — nunca reaproveitando uma
            // entidade já rastreada de uma leitura anterior no mesmo
            // DbContext (o passo 1 é uma projeção, não materializa
            // RefreshToken, então não há entidade para reaproveitar de lá;
            // ainda assim, esta consulta não reaproveita nada de fora do
            // lock). Todas as linhas não expiradas da família, ativas OU já
            // revogadas — não só as ativas.
            var rows = await dbContext.Set<RefreshToken>()
                .Where(refreshToken => refreshToken.FamilyId == familyId && refreshToken.ExpiresAt > now)
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                if (row.RevokedAt is null)
                {
                    row.RevokedAt = now;
                }
            }

            await dbContext.SaveChangesAsync(cancellationToken);

            // Invalida o cache de graça do hash de CADA linha (ativas e já
            // revogadas) — não só das que acabaram de ser marcadas aqui. O
            // cache de graça de 30s é indexado pelo hash do token antigo de
            // uma rotação, que já está revogado no banco no momento em que o
            // cliente ainda pode reapresentá-lo dentro da janela de graça; sem
            // invalidar essa entrada também, ela sobreviveria por até 30s a
            // mais, inconsistente com a revogação que acabou de acontecer.
            foreach (var row in rows)
            {
                rotationCache.Invalidate(row.TokenHash);
            }
        }
    }
}
