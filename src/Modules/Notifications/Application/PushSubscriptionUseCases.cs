using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.PushSending;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Validação de endpoint e chaves de uma assinatura de Web Push (spec 0020, anti-SSRF).</summary>
public sealed class PushSubscriptionValidator(PushOptions options)
{
    public const int MaxEndpointLength = 2048;

    /// <summary>
    /// <c>https</c>, porta 443, sem userinfo, sem fragmento, host DNS (nunca IP) igual a uma entrada da
    /// allowlist ou subdomínio dela (fronteira de ponto). Também usada no envio, para revalidar linhas antigas.
    /// </summary>
    public bool IsAllowedEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)
            || endpoint.Length > MaxEndpointLength
            || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.Port != 443
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        return options.AllowedEndpointHosts.Any(allowed => host == allowed || host.EndsWith("." + allowed, StringComparison.Ordinal));
    }

    /// <summary><c>p256dh</c> = 65 bytes (ponto não comprimido) e <c>auth</c> = 16 bytes, ambos base64url.</summary>
    public static bool AreValidKeys(string? p256dh, string? auth)
    {
        var p = string.IsNullOrWhiteSpace(p256dh) ? null : PushOptions.TryDecodeBase64Url(p256dh);
        var a = string.IsNullOrWhiteSpace(auth) ? null : PushOptions.TryDecodeBase64Url(auth);
        return p is { Length: 65 } && p[0] == 0x04 && a is { Length: 16 };
    }
}

/// <summary>
/// Registra (upsert por endpoint) e remove assinaturas de push do próprio usuário (spec 0020,
/// R1/R4/R5). O upsert é um único <c>INSERT ... ON CONFLICT</c>: sem corrida entre dois PUTs e
/// sem exceção de banco carregando o endpoint. O mesmo navegador passando a outro usuário
/// troca o dono da linha. Teto de <see cref="MaxPerUser"/> assinaturas por usuário: passando
/// dele, as de <c>LastSeenAt</c> mais antigo são descartadas.
/// </summary>
public sealed class PushSubscriptionUseCases(DbContext dbContext, TimeProvider timeProvider)
{
    public const int MaxPerUser = 10;

    public async Task UpsertAsync(Guid userId, string endpoint, string p256dh, string auth, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var id = Guid.NewGuid();

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "PushSubscriptions" ("Id", "UserId", "Endpoint", "P256dh", "Auth", "CreatedAt", "LastSeenAt")
            VALUES ({id}, {userId}, {endpoint}, {p256dh}, {auth}, {now}, {now})
            ON CONFLICT ("Endpoint") DO UPDATE
            SET "UserId" = EXCLUDED."UserId", "P256dh" = EXCLUDED."P256dh", "Auth" = EXCLUDED."Auth", "LastSeenAt" = EXCLUDED."LastSeenAt"
            """,
            cancellationToken);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM "PushSubscriptions"
            WHERE "Id" IN (
                SELECT "Id" FROM "PushSubscriptions"
                WHERE "UserId" = {userId}
                ORDER BY "LastSeenAt" DESC, "Id"
                OFFSET {MaxPerUser})
            """,
            cancellationToken);
    }

    /// <summary>Idempotente; só apaga a assinatura do próprio usuário.</summary>
    public Task<int> DeleteAsync(Guid userId, string endpoint, CancellationToken cancellationToken) =>
        dbContext.Set<PushSubscription>()
            .Where(subscription => subscription.UserId == userId && subscription.Endpoint == endpoint)
            .ExecuteDeleteAsync(cancellationToken);
}
