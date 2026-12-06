using Microsoft.AspNetCore.Authorization;

namespace Fecha11.Modules.Identity.Infrastructure.Authorization;

/// <summary>
/// Requisito da policy <c>Fecha11.Shared.Authorization.Policies.EmailVerified</c>
/// (R7, spec 0002) — sem parâmetros, satisfeito por
/// <see cref="EmailVerifiedHandler"/>.
/// </summary>
public sealed class EmailVerifiedRequirement : IAuthorizationRequirement;
