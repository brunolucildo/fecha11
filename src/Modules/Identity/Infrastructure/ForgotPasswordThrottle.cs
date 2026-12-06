using System.Collections.Concurrent;

namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Limite de 1 pedido de redefinição a cada 60s por e-mail normalizado
/// (plano da spec 0004, "Decisões") — mirror exato de
/// <see cref="ResendVerificationThrottle"/>, classe própria em vez de
/// generalizar a existente (sem abstração especulativa, `.docs/DEVELOPMENT.md`;
/// a existente já é pequena e específica do nome do fluxo que atende).
/// Complementar ao rate limit por IP já aplicado via
/// <see cref="RateLimiterPolicyNames.AuthEndpoints"/>. Sem isso, um atacante
/// poderia martelar o pedido de redefinição para a conta de uma vítima,
/// girando o <c>SecurityStamp</c> dela repetidamente (invalidando o link
/// legítimo que ela já tinha) e consumindo a cota gratuita do Resend.
///
/// Implementado com <see cref="ConcurrentDictionary{TKey,TValue}"/> simples
/// (sem <c>IMemoryCache</c>, sem dependência nova) e registrado como
/// singleton no módulo Identity.
/// </summary>
public sealed class ForgotPasswordThrottle
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAttemptByEmail = new();

    /// <summary>
    /// Registra uma tentativa de pedido de redefinição para
    /// <paramref name="email"/>. Retorna <see langword="true"/> se a
    /// tentativa deve ser bloqueada (já houve uma tentativa para o mesmo
    /// e-mail dentro da janela de 60s).
    /// </summary>
    public bool ShouldThrottle(string email)
    {
        var key = email.Trim().ToUpperInvariant();

        while (true)
        {
            var now = DateTimeOffset.UtcNow;

            if (_lastAttemptByEmail.TryGetValue(key, out var lastAttempt))
            {
                if (now - lastAttempt < Window)
                {
                    return true;
                }

                if (_lastAttemptByEmail.TryUpdate(key, now, lastAttempt))
                {
                    return false;
                }

                // Outra requisição concorrente alterou o valor entre o
                // TryGetValue e o TryUpdate — tenta de novo.
                continue;
            }

            if (_lastAttemptByEmail.TryAdd(key, now))
            {
                return false;
            }

            // Outra requisição concorrente inseriu a chave primeiro — tenta de novo.
        }
    }
}
