using Fecha11.Modules.Identity.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Fecha11.Modules.Identity.Infrastructure.Authorization;

/// <summary>
/// Satisfaz <see cref="EmailVerifiedRequirement"/> checando
/// <c>ApplicationUser.EmailConfirmed</c> via <see cref="UserManager{TUser}.GetUserAsync"/>
/// (nunca lendo claim manualmente — R7, plano da spec 0002, "Decisões e
/// premissas"). Usuário não autenticado ou não encontrado nunca satisfaz o
/// requisito (o handler simplesmente não chama <c>Succeed</c>).
/// </summary>
public sealed class EmailVerifiedHandler(UserManager<ApplicationUser> userManager)
    : AuthorizationHandler<EmailVerifiedRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        EmailVerifiedRequirement requirement)
    {
        var user = await userManager.GetUserAsync(context.User);
        if (user is { EmailConfirmed: true })
        {
            context.Succeed(requirement);
        }
    }
}
