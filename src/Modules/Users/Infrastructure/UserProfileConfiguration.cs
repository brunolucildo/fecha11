using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Users.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="UserProfile"/>, aplicada pelo host via
/// <c>ApplyConfigurationsFromAssembly</c> (ver <c>Fecha11DbContext</c>).
/// Nenhuma navegação para <c>ApplicationUser</c> aqui — a FK cross-módulo é
/// declarada só pelo host (ADR 0008).
/// </summary>
public sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.ToTable("UserProfiles");

        builder.HasKey(profile => profile.Id);

        // O valor de `Id` vem sempre de fora (o mesmo Guid do ApplicationUser
        // já criado no módulo Identity) — nunca gerado pelo banco.
        builder.Property(profile => profile.Id).ValueGeneratedNever();

        builder.Property(profile => profile.FullName).IsRequired();
    }
}
