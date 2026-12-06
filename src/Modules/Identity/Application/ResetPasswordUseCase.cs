using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="ResetPasswordUseCase"/>.</summary>
public enum ResetPasswordOutcome
{
    InvalidOrExpired,
    PasswordPolicyFailed,
    Success,
}

/// <summary>
/// Resultado de <see cref="ResetPasswordUseCase.ExecuteAsync"/> — carrega os
/// <see cref="IdentityError"/> só quando o outcome é
/// <see cref="ResetPasswordOutcome.PasswordPolicyFailed"/> (controller traduz
/// em <c>ValidationProblem</c>, mesmo padrão de <c>RegisterUserUseCase</c>).
/// </summary>
public sealed class ResetPasswordResult
{
    private ResetPasswordResult(ResetPasswordOutcome outcome, IReadOnlyList<IdentityError> errors)
    {
        Outcome = outcome;
        Errors = errors;
    }

    public ResetPasswordOutcome Outcome { get; }

    public IReadOnlyList<IdentityError> Errors { get; }

    public static ResetPasswordResult InvalidOrExpired() => new(ResetPasswordOutcome.InvalidOrExpired, []);

    public static ResetPasswordResult PasswordPolicyFailed(IEnumerable<IdentityError> errors) =>
        new(ResetPasswordOutcome.PasswordPolicyFailed, errors.ToArray());

    public static ResetPasswordResult Success() => new(ResetPasswordOutcome.Success, []);
}

/// <summary>
/// Caso de uso de redefinição de senha a partir do link de "esqueci minha
/// senha" (R3, R4, R7 — `.specs/0004-password-recovery-change.md`). Espelha o
/// padrão de <see cref="ConfirmEmailUseCase"/> (decodificação do token
/// Base64Url → Base64, <c>userId</c> como <c>string?</c> tratado como "não
/// corresponde a ninguém" quando malformado) e de
/// <see cref="RegisterUserUseCase"/> (mapeamento genérico de
/// <see cref="IdentityError"/>, sem filtrar código a código).
///
/// Sucesso também confirma o e-mail (decisão B2 do plano — receber e usar o
/// link de redefinição prova posse do e-mail tanto quanto o link de
/// verificação) e limpa o lockout (achado I6 do Advisor), além de revogar
/// TODAS as famílias de refresh token do usuário (R7, caminho de
/// redefinição — o usuário não estava logado em lugar nenhum "conhecido" para
/// preservar).
/// </summary>
public sealed class ResetPasswordUseCase(
    UserManager<ApplicationUser> userManager,
    RefreshTokenRevoker refreshTokenRevoker)
{
    public async Task<ResetPasswordResult> ExecuteAsync(
        string? userIdRaw,
        string? token,
        string newPassword,
        CancellationToken cancellationToken)
    {
        // `userIdRaw` malformado cai no mesmo branch de "não corresponde a
        // ninguém" que um `userId` inexistente — nunca diferenciado (mesmo
        // princípio de ConfirmEmailUseCase).
        if (!Guid.TryParse(userIdRaw, out var userId))
        {
            return ResetPasswordResult.InvalidOrExpired();
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return ResetPasswordResult.InvalidOrExpired();
        }

        byte[] tokenBytes;
        try
        {
            tokenBytes = WebEncoders.Base64UrlDecode(token ?? string.Empty);
        }
        catch (FormatException)
        {
            return ResetPasswordResult.InvalidOrExpired();
        }

        var decodedToken = Convert.ToBase64String(tokenBytes);
        var result = await userManager.ResetPasswordAsync(user, decodedToken, newPassword);

        if (!result.Succeeded)
        {
            // O DataProtectorTokenProvider não distingue token inválido de
            // expirado — mesmo outcome único de ConfirmEmailUseCase. Qualquer
            // outro erro (ex. política de senha) é tratado de forma genérica,
            // sem filtrar código a código (mesmo padrão de RegisterUserUseCase,
            // achado M7 do Advisor): o pior caso é uma mensagem do Identity em
            // inglês para um erro que não deveria acontecer no caminho normal.
            //
            // Senha fraca não consome o token: o DataProtectorTokenProvider só
            // invalida por uso quando ResetPasswordAsync tem sucesso — o
            // mesmo link continua válido para uma nova tentativa.
            return result.Errors.Any(error => error.Code == "InvalidToken")
                ? ResetPasswordResult.InvalidOrExpired()
                : ResetPasswordResult.PasswordPolicyFailed(result.Errors);
        }

        // B2: uma redefinição bem-sucedida também confirma o e-mail —
        // idempotente se já estava confirmado.
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
        }

        // Achado I6: limpa qualquer lockout acumulado — o usuário acabou de
        // provar posse do e-mail, não faz sentido continuar bloqueado.
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);

        // R7, caminho de redefinição: revoga TODAS as famílias, sem exceção.
        await refreshTokenRevoker.RevokeAllForUserAsync(user.Id, exceptFamilyId: null, cancellationToken);

        return ResetPasswordResult.Success();
    }
}
