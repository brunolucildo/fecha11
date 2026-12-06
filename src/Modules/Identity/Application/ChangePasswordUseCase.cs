using System.Security.Claims;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="ChangePasswordUseCase"/>.</summary>
public enum ChangePasswordOutcome
{
    IncorrectCurrentPassword,
    PasswordPolicyFailed,
    Success,
}

/// <summary>
/// Resultado de <see cref="ChangePasswordUseCase.ExecuteAsync"/> — carrega os
/// <see cref="IdentityError"/> só quando o outcome é
/// <see cref="ChangePasswordOutcome.PasswordPolicyFailed"/> (controller
/// traduz em <c>ValidationProblem</c>, mesmo padrão de
/// <see cref="ResetPasswordResult"/>/<c>RegisterUserUseCase</c>).
/// </summary>
public sealed class ChangePasswordResult
{
    private ChangePasswordResult(ChangePasswordOutcome outcome, IReadOnlyList<IdentityError> errors)
    {
        Outcome = outcome;
        Errors = errors;
    }

    public ChangePasswordOutcome Outcome { get; }

    public IReadOnlyList<IdentityError> Errors { get; }

    public static ChangePasswordResult IncorrectCurrentPassword() =>
        new(ChangePasswordOutcome.IncorrectCurrentPassword, []);

    public static ChangePasswordResult PasswordPolicyFailed(IEnumerable<IdentityError> errors) =>
        new(ChangePasswordOutcome.PasswordPolicyFailed, errors.ToArray());

    public static ChangePasswordResult Success() => new(ChangePasswordOutcome.Success, []);
}

/// <summary>
/// Caso de uso de troca de senha autenticada (R5, R6, R7 caminho de troca —
/// `.specs/0004-password-recovery-change.md`). Resolve o usuário pelo mesmo
/// caminho de <see cref="GetCurrentUserUseCase"/> (<c>UserManager.GetUserAsync</c>
/// sobre o <see cref="ClaimsPrincipal"/> já autenticado pelo middleware JWT) e
/// espelha a sequência de lockout de <see cref="LoginUseCase"/> em volta da
/// checagem de senha (<c>IsLockedOutAsync</c>/<c>AccessFailedAsync</c>/<c>ResetAccessFailedCountAsync</c>).
///
/// Sucesso revoga todas as famílias de refresh token do usuário, EXCETO a da
/// sessão que fez a troca (R7 — "a sessão atual continua funcionando"),
/// resolvida a partir do cookie de refresh apresentado na requisição (plano,
/// "Troca autenticada (change-password): revoga tudo, exceto a sessão
/// atual" — duas regras específicas, não simplificar):
/// 1) a linha encontrada pelo hash do cookie precisa pertencer ao mesmo
///    usuário autenticado;
/// 2) a busca não exige <c>RevokedAt == null</c>, só <c>UserId</c> e
///    <c>ExpiresAt</c> (absoluto) ainda não vencido — evita um falso negativo
///    se outra aba rotacionou o cookie um instante antes desta troca.
/// Se o cookie estiver ausente, ou não corresponder a nenhuma linha válida do
/// próprio usuário, revoga TUDO (fail-closed, caso de borda aceito e
/// documentado no plano).
/// </summary>
public sealed class ChangePasswordUseCase(
    UserManager<ApplicationUser> userManager,
    RefreshTokenRevoker refreshTokenRevoker,
    DbContext dbContext)
{
    public async Task<ChangePasswordResult> ExecuteAsync(
        ClaimsPrincipal principal,
        string currentPassword,
        string newPassword,
        string? presentedRefreshToken,
        CancellationToken cancellationToken)
    {
        var user = await userManager.GetUserAsync(principal);
        if (user is null)
        {
            // Não deveria acontecer (o [Authorize(Policy = EmailVerified)] já
            // exige um ClaimsPrincipal autenticado e com conta existente) —
            // defesa em profundidade, mesmo princípio de GetCurrentUserUseCase/
            // AuthController.Me: nunca um 500, cai no outcome genérico mais
            // seguro (nada troca, nada é revogado).
            return ChangePasswordResult.IncorrectCurrentPassword();
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            // Mesma sequência de LoginUseCase: bloqueado é sempre o outcome
            // genérico, sem sequer tentar ChangePasswordAsync.
            return ChangePasswordResult.IncorrectCurrentPassword();
        }

        var result = await userManager.ChangePasswordAsync(user, currentPassword, newPassword);

        if (!result.Succeeded)
        {
            if (result.Errors.Any(error => error.Code == "PasswordMismatch"))
            {
                // Achado I3 do Advisor: sem isto, um access token roubado
                // (válido por até 15 min) permitiria adivinhar a senha atual
                // sem lockout nenhum, só o rate limit por IP (contornável
                // trocando de IP).
                await userManager.AccessFailedAsync(user);
                return ChangePasswordResult.IncorrectCurrentPassword();
            }

            // Qualquer outro erro (política de senha) — mesmo tratamento
            // genérico de ResetPasswordUseCase, sem filtrar código a código.
            return ChangePasswordResult.PasswordPolicyFailed(result.Errors);
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var exceptFamilyId = await ResolveCurrentFamilyIdAsync(user.Id, presentedRefreshToken, cancellationToken);

        await refreshTokenRevoker.RevokeAllForUserAsync(user.Id, exceptFamilyId, cancellationToken);

        return ChangePasswordResult.Success();
    }

    /// <summary>
    /// Resolve a família de refresh token da sessão que fez a troca, a partir
    /// do valor em texto puro do cookie <c>fecha11_refresh</c> apresentado na
    /// requisição (ou <c>null</c>, se ausente). Duas regras específicas
    /// (plano, "Troca autenticada"): o <c>UserId</c> da linha encontrada
    /// precisa ser o do usuário autenticado, e a busca não filtra por
    /// <c>RevokedAt</c> — só por <c>ExpiresAt > now</c> — porque a família
    /// continua sendo a sessão atual mesmo que a linha específica já tenha
    /// sido substituída por uma rotação concorrente de outra aba.
    /// </summary>
    private async Task<Guid?> ResolveCurrentFamilyIdAsync(
        Guid userId,
        string? presentedRefreshToken,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(presentedRefreshToken))
        {
            return null;
        }

        var tokenHash = RefreshTokenHasher.Hash(presentedRefreshToken);
        var now = DateTimeOffset.UtcNow;

        var row = await dbContext.Set<RefreshToken>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                refreshToken =>
                    refreshToken.TokenHash == tokenHash
                    && refreshToken.UserId == userId
                    && refreshToken.ExpiresAt > now,
                cancellationToken);

        return row?.FamilyId;
    }
}
