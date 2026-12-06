namespace Fecha11.Shared.Authorization;

/// <summary>
/// Nomes de <c>AuthorizationPolicy</c> compartilhados entre módulos e com o
/// host (ADR 0008, R7 da spec 0002). Constantes, nunca strings soltas — a
/// spec 0003 (login/sessão) reaproveita <see cref="EmailVerified"/> ao
/// proteger rotas reais, inclusive como possível <c>FallbackPolicy</c>.
/// </summary>
public static class Policies
{
    /// <summary>
    /// Exige que o usuário autenticado tenha o e-mail confirmado
    /// (<c>ApplicationUser.EmailConfirmed</c>). Ver
    /// <c>EmailVerifiedHandler</c>/<c>EmailVerifiedRequirement</c> no módulo
    /// Identity.
    /// </summary>
    public const string EmailVerified = "EmailVerified";
}
