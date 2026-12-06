using System.Security.Claims;
using Fecha11.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Corpo de sucesso de <c>GET /api/v1/auth/me</c> — só <c>{ id, email }</c> (ADR 0009).</summary>
public sealed record CurrentUser(Guid Id, string Email);

/// <summary>
/// Caso de uso de <c>/me</c> (R7 — primeiro endpoint de negócio protegido de
/// verdade do projeto, ADR 0009). Busca o usuário a partir do
/// <see cref="ClaimsPrincipal"/> já autenticado pelo middleware JWT, pelo
/// mesmo caminho (<c>UserManager.GetUserAsync</c>, lê
/// <see cref="ClaimTypes.NameIdentifier"/>) já usado por
/// <c>EmailVerifiedHandler</c> — nenhum código novo de leitura de claim.
/// </summary>
public sealed class GetCurrentUserUseCase(UserManager<ApplicationUser> userManager)
{
    public async Task<CurrentUser?> ExecuteAsync(ClaimsPrincipal principal)
    {
        var user = await userManager.GetUserAsync(principal);
        return user is null ? null : new CurrentUser(user.Id, user.Email!);
    }
}
