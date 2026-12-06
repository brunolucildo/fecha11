using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Fecha11.Modules.Identity.Infrastructure.Authentication;

/// <summary>
/// Tudo que uma resposta de sucesso de <c>POST /api/v1/auth/refresh</c>
/// precisa devolver — gravado no cache de graça (<see cref="RefreshTokenRotationCache"/>)
/// com a chave sendo o hash do token APRESENTADO (o antigo, nunca o novo),
/// para que uma segunda chamada concorrente com o mesmo token antigo, dentro
/// da janela de 30s, converja para exatamente esta mesma resposta em vez de
/// gerar uma terceira rotação (ADR 0009, item 5).
/// </summary>
public sealed record RotationResult(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    Guid UserId,
    string Email);

/// <summary>
/// Cache de curta duração (<see cref="IMemoryCache"/>, built-in do ASP.NET
/// Core, sem pacote novo) usado só pela rotação de refresh token (ADR 0009,
/// item 5 — "não seguir a cadeia"). TTL de 30s: a janela de tolerância que
/// permite duas requisições concorrentes com o mesmo token antigo convergirem
/// para a mesma resposta, sem abrir mão de detectar reuso real fora dela.
///
/// Singleton: o <see cref="IMemoryCache"/> por trás já é thread-safe por
/// conta própria — não há nenhuma dependência Scoped aqui que justificasse um
/// ciclo de vida mais curto.
/// </summary>
public sealed class RefreshTokenRotationCache(IMemoryCache cache)
{
    private static readonly TimeSpan GraceWindow = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Um semáforo (1,1) por <c>FamilyId</c> de refresh token — fix de duas
    /// corridas reais encontradas em revisão (Tester + Advisor, achados I2):
    /// (1) sem serializar nada, há uma janela entre a revogação condicional
    /// no banco e o <see cref="Store"/> no cache em que uma segunda
    /// requisição verdadeiramente concorrente com o MESMO token antigo pode
    /// encontrar a linha já revogada mas o cache ainda vazio, e tratar isso
    /// como reuso real (revogando a família inteira por engano); (2) travar
    /// só pelo hash do token apresentado (desenho anterior) não serializava
    /// um token A já revogado (reuso fora da janela, dispara revogação da
    /// família) contra um token B — filho ativo da MESMA família sendo
    /// rotacionado legitimamente ao mesmo tempo —, podendo deixar um filho
    /// novo vivo numa família que acabou de ser marcada como comprometida.
    /// Travar por família fecha as duas janelas de uma vez: toda rotação
    /// legítima e toda revogação de família da mesma família competem pelo
    /// mesmo semáforo; famílias diferentes nunca competem entre si.
    /// Singleton (mesmo ciclo de vida desta classe): um
    /// <see cref="ConcurrentDictionary{TKey,TValue}"/> cresce um semáforo por
    /// família já rotacionada uma vez na vida do processo — dívida aceita,
    /// documentada, não uma lógica de limpeza para esta correção.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> rotationLocks = new();

    public void Store(string oldTokenHash, RotationResult result) =>
        cache.Set(CacheKey(oldTokenHash), result, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = GraceWindow,
        });

    public bool TryGet(string oldTokenHash, out RotationResult? result) =>
        cache.TryGetValue(CacheKey(oldTokenHash), out result);

    /// <summary>
    /// Remove a entrada de graça do token (se existir) — usado pelo logout
    /// (achado I5, revisão final): sem isto, apresentar o mesmo token dentro
    /// dos 30s seguintes a um logout bem-sucedido encontraria o cache de
    /// graça ainda vivo e devolveria a resposta cacheada, ignorando que o
    /// usuário acabou de encerrar a sessão.
    /// </summary>
    public void Invalidate(string oldTokenHash) => cache.Remove(CacheKey(oldTokenHash));

    /// <summary>
    /// Serializa, dentro do processo, qualquer tentativa concorrente de
    /// rotacionar/revogar a mesma família de refresh token (<c>FamilyId</c>,
    /// não mais o hash do token apresentado — ver doc de
    /// <see cref="rotationLocks"/>). O chamador deve manter o lock (dentro do
    /// <c>using</c>) por toda a sequência de busca+revogação
    /// condicional+inserção do filho+<see cref="Store"/> (ou +revogação de
    /// família, no caminho de reuso real) — só liberar depois de o cache já
    /// estar preenchido ou a família já revogada.
    /// </summary>
    public async Task<IDisposable> AcquireRotationLockAsync(string lockKey)
    {
        var semaphore = rotationLocks.GetOrAdd(lockKey, static _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync().ConfigureAwait(false);
        return new RotationLockRelease(semaphore);
    }

    private static string CacheKey(string oldTokenHash) => $"refresh-token-rotation:{oldTokenHash}";

    private sealed class RotationLockRelease(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }
}
