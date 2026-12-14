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

        // Campos da spec 0005 (fatia 1) — todos anuláveis de propósito
        // (futura anonimização de conta sem migration nova).
        // Chave do objeto no storage (`avatars/{guid:N}.jpg`, 44 caracteres).
        builder.Property(profile => profile.PhotoKey).HasMaxLength(100);

        builder.Property(profile => profile.BirthDate);

        builder.Property(profile => profile.Phone).HasMaxLength(20);

        builder.Property(profile => profile.AddressStreet).HasMaxLength(200);

        builder.Property(profile => profile.AddressCity).HasMaxLength(100);

        builder.Property(profile => profile.AddressState).HasMaxLength(2);

        builder.Property(profile => profile.AddressZipCode).HasMaxLength(8);
    }
}
