using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Hangfire;
using Microsoft.AspNetCore.Identity;

namespace Fecha11.Modules.Identity.Application;

/// <summary>
/// Caso de uso de reenvio do e-mail de verificação (R6 —
/// `.specs/0002-user-registration-email-verification.md`). Extraído do
/// <c>AuthController</c> (item de controller gordo do ciclo de revisão do
/// Advisor) — o controller sempre responde <c>202</c>, independente do que
/// este caso de uso fizer internamente.
///
/// Nunca retorna nenhuma informação sobre o estado da conta (R2 — nenhuma
/// branch pode vazar informação diferente para quem chama). Gira o
/// <c>SecurityStamp</c> antes de enfileirar o job, invalidando qualquer token
/// anterior (ambos derivam do mesmo <c>SecurityStamp</c>).
/// </summary>
public sealed class ResendVerificationUseCase(
    UserManager<ApplicationUser> userManager,
    IBackgroundJobClient backgroundJobClient,
    ResendVerificationThrottle resendThrottle)
{
    public async Task ExecuteAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || resendThrottle.ShouldThrottle(email))
        {
            return;
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is null || user.EmailConfirmed)
        {
            return;
        }

        await userManager.UpdateSecurityStampAsync(user);
        backgroundJobClient.Enqueue<SendVerificationEmailJob>(
            job => job.ExecuteAsync(user.Id, CancellationToken.None));
    }
}
