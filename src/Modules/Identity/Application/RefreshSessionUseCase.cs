using System.Security.Cryptography;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="RefreshSessionUseCase"/>.</summary>
public enum RefreshSessionOutcome
{
    /// <summary>
    /// Falha genérica (ADR 0009): cookie/token ausente, inexistente, expirado
    /// naturalmente, conta em estado inválido, ou reuso fora da janela de
    /// graça (que também revoga a família inteira por trás). O controller
    /// nunca diferencia esses casos — mesmo 401 Problem Details sempre.
    /// </summary>
    Invalid,

    Success,
}

/// <summary>
/// Resultado de <see cref="RefreshSessionUseCase.ExecuteAsync"/> — mesmo
/// estilo de <c>LoginResult</c>/<c>LoginOutcome</c> (ver <c>LoginUseCase</c>).
/// </summary>
public sealed class RefreshSessionResult
{
    private RefreshSessionResult(RefreshSessionOutcome outcome, RotationResult? rotation)
    {
        Outcome = outcome;
        Rotation = rotation;
    }

    public RefreshSessionOutcome Outcome { get; }

    public RotationResult? Rotation { get; }

    public static RefreshSessionResult Invalid() => new(RefreshSessionOutcome.Invalid, null);

    public static RefreshSessionResult Success(RotationResult rotation) =>
        new(RefreshSessionOutcome.Success, rotation);
}

/// <summary>
/// Caso de uso de <c>POST /api/v1/auth/refresh</c> (R4 — spec 0003). Sequência
/// exata exigida pelo plano/ADR 0009 ("Refresh token: rotação, corrida e
/// detecção de reuso") — nunca "seguir a cadeia" a partir de
/// <c>ReplacedByTokenHash</c> (desenho descartado, bugado para corrida
/// concorrente): atualização condicional no banco (<c>ExecuteUpdateAsync</c>)
/// + cache de graça de 30s (<see cref="RefreshTokenRotationCache"/>) para
/// convergir chamadas verdadeiramente concorrentes com o mesmo token antigo
/// na mesma resposta, sem gerar uma terceira rotação nem um cookie órfão.
/// </summary>
public sealed class RefreshSessionUseCase(
    DbContext dbContext,
    UserManager<ApplicationUser> userManager,
    JwtTokenGenerator jwtTokenGenerator,
    RefreshTokenRotationCache rotationCache)
{
    public async Task<RefreshSessionResult> ExecuteAsync(string presentedTokenPlainText, CancellationToken cancellationToken)
    {
        var presentedHash = RefreshTokenHasher.Hash(presentedTokenPlainText);

        // Leitura inicial fora de qualquer lock — simples, sem side-effect.
        // Serve só para descartar rápido um hash desconhecido sem nunca criar
        // uma entrada de lock (achado do Advisor, revisão final, I3 — um
        // dicionário de locks que crescesse para qualquer cookie, mesmo
        // lixo/inexistente, não teria limite) e para descobrir a FamilyId,
        // chave do lock abaixo.
        var initialRow = await dbContext.Set<RefreshToken>()
            .FirstOrDefaultAsync(refreshToken => refreshToken.TokenHash == presentedHash, cancellationToken);

        if (initialRow is null)
        {
            return RefreshSessionResult.Invalid();
        }

        // Lock por FAMÍLIA, não mais pelo hash do token apresentado (achado
        // do Advisor, revisão final, I2): travar só por hash não serializava
        // um token A já revogado (reuso fora da janela, dispara revogação da
        // família inteira) contra um token B — filho ativo da MESMA família,
        // sendo rotacionado legitimamente ao mesmo tempo —, podendo deixar um
        // filho novo vivo numa família que acabou de ser marcada como
        // comprometida. Ver doc de `RefreshTokenRotationCache.rotationLocks`.
        using var rotationLock = await rotationCache.AcquireRotationLockAsync(initialRow.FamilyId.ToString());

        // Relido DENTRO do lock: o estado pode ter mudado entre a leitura
        // inicial (fora do lock) e a aquisição do lock — outra requisição
        // concorrente da mesma família pode ter revogado/rotacionado
        // enquanto esperávamos.
        var row = await dbContext.Set<RefreshToken>()
            .FirstOrDefaultAsync(refreshToken => refreshToken.TokenHash == presentedHash, cancellationToken);

        if (row is null)
        {
            return RefreshSessionResult.Invalid();
        }

        var now = DateTimeOffset.UtcNow;

        if (row.ExpiresAt <= now)
        {
            // Expiração natural — não é um sinal de ataque, não envolve o
            // cache de graça nem revogação de família (ADR 0009).
            return RefreshSessionResult.Invalid();
        }

        if (row.RevokedAt is not null)
        {
            return await HandleAlreadyRevokedAsync(presentedHash, row.FamilyId, cancellationToken);
        }

        var user = await userManager.FindByIdAsync(row.UserId.ToString());
        if (user is null || await userManager.IsLockedOutAsync(user) || !user.EmailConfirmed)
        {
            // Defesa em profundidade: o token continua vivo no banco — não é
            // um sinal de reuso malicioso, só um estado de conta que não
            // deveria ter sessão agora (ADR 0009).
            return RefreshSessionResult.Invalid();
        }

        var (newTokenPlainText, newTokenHash) = GenerateRefreshToken();

        // Revogação atômica condicional: `0` linhas afetadas significa que
        // outra requisição concorrente já venceu a corrida um instante antes
        // (ADR 0009, item 5).
        var affected = await dbContext.Set<RefreshToken>()
            .Where(refreshToken => refreshToken.Id == row.Id && refreshToken.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(refreshToken => refreshToken.RevokedAt, now)
                    .SetProperty(refreshToken => refreshToken.ReplacedByTokenHash, newTokenHash),
                cancellationToken);

        if (affected == 0)
        {
            return await HandleAlreadyRevokedAsync(presentedHash, row.FamilyId, cancellationToken);
        }

        dbContext.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = row.UserId,
            FamilyId = row.FamilyId,
            TokenHash = newTokenHash,
            CreatedAt = now,
            // Herdado da linha original, nunca recalculado (ADR 0009) —
            // validade absoluta por família.
            ExpiresAt = row.ExpiresAt,
            RevokedAt = null,
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var accessToken = jwtTokenGenerator.Generate(user);

        var rotation = new RotationResult(
            accessToken.Token,
            accessToken.ExpiresAt,
            newTokenPlainText,
            row.ExpiresAt,
            user.Id,
            user.Email!);

        // Chave do cache é o hash do token APRESENTADO (o antigo) — uma
        // segunda chamada concorrente que apresente o mesmo token antigo
        // converge para esta mesma resposta (ADR 0009).
        rotationCache.Store(presentedHash, rotation);

        return RefreshSessionResult.Success(rotation);
    }

    /// <summary>
    /// Chamado quando o token apresentado já está revogado — seja porque já
    /// estava assim ao ser lido, seja porque outra requisição concorrente
    /// acabou de vencer a corrida de revogação (ADR 0009, item 5).
    /// </summary>
    private async Task<RefreshSessionResult> HandleAlreadyRevokedAsync(
        string presentedTokenHash,
        Guid familyId,
        CancellationToken cancellationToken)
    {
        if (rotationCache.TryGet(presentedTokenHash, out var cached) && cached is not null)
        {
            // Convergência: a mesma resposta já gerada por quem venceu a
            // corrida, sem tocar o banco de novo.
            return RefreshSessionResult.Success(cached);
        }

        // TTL expirado, ou nunca foi cacheado — reuso real fora da janela de
        // graça: revoga a família inteira (ADR 0009). O cliente nunca sabe
        // que uma revogação em massa aconteceu — mesma mensagem genérica.
        await dbContext.Set<RefreshToken>()
            .Where(refreshToken => refreshToken.FamilyId == familyId && refreshToken.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(refreshToken => refreshToken.RevokedAt, DateTimeOffset.UtcNow),
                cancellationToken);

        return RefreshSessionResult.Invalid();
    }

    private static (string PlainText, string Hash) GenerateRefreshToken()
    {
        var plainText = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (plainText, RefreshTokenHasher.Hash(plainText));
    }
}
