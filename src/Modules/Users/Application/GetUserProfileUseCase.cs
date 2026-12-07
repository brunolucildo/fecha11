using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Dados de perfil do próprio usuário (R1, R6 — `.specs/0005-user-profile-preferences.md`).
/// <c>DisplayName</c> é computado a partir de <c>FullName</c> via
/// <see cref="DisplayNameFormatter"/>. <c>PhotoUrl</c> é sempre <c>null</c>
/// nesta fatia (somente leitura, upload fica para o P1). Nunca inclui
/// e-mail — o módulo Users não pode ler <c>ApplicationUser.Email</c> (ADR
/// 0007/0008); o front compõe com <c>GET /api/v1/auth/me</c>.
/// </summary>
public sealed record ProfileResult(
    Guid Id,
    string FullName,
    string DisplayName,
    string? PhotoUrl,
    DateOnly? BirthDate,
    string? Phone,
    string? AddressStreet,
    string? AddressCity,
    string? AddressState,
    string? AddressZipCode);

/// <summary>
/// Caso de uso de <c>GET /api/v1/me/profile</c> (R1). Lê o <see cref="DbContext"/>
/// abstrato do EF Core, nunca o <c>Fecha11DbContext</c> concreto (ADR 0007/0008),
/// pelo <c>userId</c> extraído do claim do JWT pelo controller — este módulo
/// nunca referencia <c>ApplicationUser</c>/<c>UserManager</c>.
/// </summary>
public sealed class GetUserProfileUseCase(DbContext dbContext)
{
    public async Task<ProfileResult?> ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await dbContext.Set<UserProfile>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == userId, cancellationToken);

        return profile is null ? null : ToResult(profile);
    }

    internal static ProfileResult ToResult(UserProfile profile) => new(
        profile.Id,
        profile.FullName,
        DisplayNameFormatter.Format(profile.FullName),
        profile.PhotoUrl,
        profile.BirthDate,
        profile.Phone,
        profile.AddressStreet,
        profile.AddressCity,
        profile.AddressState,
        profile.AddressZipCode);
}
