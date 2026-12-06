using Fecha11.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="ConfirmEmailUseCase"/>.</summary>
public enum ConfirmEmailOutcome
{
    InvalidOrExpired,
    AlreadyVerified,
    Confirmed,
}

/// <summary>
/// Caso de uso de confirmação de e-mail (R5, R9 —
/// `.specs/0002-user-registration-email-verification.md`). Extraído do
/// <c>AuthController</c> (item de controller gordo do ciclo de revisão do
/// Advisor) — o controller só traduz o <see cref="ConfirmEmailOutcome"/> em
/// <c>IActionResult</c>/Problem Details.
///
/// Token Base64Url-decodificado antes de <c>ConfirmEmailAsync</c> (ver
/// <see cref="Fecha11.Modules.Identity.Infrastructure.EmailSending.SendVerificationEmailJob"/>,
/// que o codifica ao montar o link). Checa <c>EmailConfirmed</c> antes de
/// validar o token: clique duplicado numa conta já verificada é idempotente,
/// não um erro (R9).
/// </summary>
public sealed class ConfirmEmailUseCase(UserManager<ApplicationUser> userManager)
{
    public async Task<ConfirmEmailOutcome> ExecuteAsync(string? userId, string? token)
    {
        // `userId` é `string` (não `Guid`) de propósito: um valor malformado
        // deve cair no mesmo "link inválido ou expirado" abaixo, não num erro
        // de validação automática do model binding do `[ApiController]` para
        // um `Guid` que não faz parse (contrato HTTP único, bug do ciclo 1 de
        // correção).
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ConfirmEmailOutcome.InvalidOrExpired;
        }

        var user = await userManager.FindByIdAsync(parsedUserId.ToString());
        if (user is null)
        {
            // Usuário inexistente usa o mesmo outcome de token
            // inválido/expirado — nunca revela que o usuário não existe.
            return ConfirmEmailOutcome.InvalidOrExpired;
        }

        if (user.EmailConfirmed)
        {
            // R9: clique duplicado é idempotente, não é erro.
            return ConfirmEmailOutcome.AlreadyVerified;
        }

        byte[] tokenBytes;
        try
        {
            tokenBytes = WebEncoders.Base64UrlDecode(token ?? string.Empty);
        }
        catch (FormatException)
        {
            return ConfirmEmailOutcome.InvalidOrExpired;
        }

        var decodedToken = Convert.ToBase64String(tokenBytes);
        var result = await userManager.ConfirmEmailAsync(user, decodedToken);

        // O DataProtectorTokenProvider não distingue token inválido de
        // expirado — outcome único (plano, "Contratos HTTP").
        return result.Succeeded ? ConfirmEmailOutcome.Confirmed : ConfirmEmailOutcome.InvalidOrExpired;
    }
}
