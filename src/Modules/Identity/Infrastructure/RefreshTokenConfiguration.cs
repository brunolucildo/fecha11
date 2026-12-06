using Fecha11.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Mapeamento de <see cref="RefreshToken"/> — intra-módulo (ADR 0008): a FK
/// para <see cref="ApplicationUser"/> é configurada normalmente aqui, sem
/// precisar de <c>CrossModuleRelationships</c> do host (reservado só para FK
/// entre entidades de módulos diferentes).
/// </summary>
public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.HasKey(refreshToken => refreshToken.Id);

        builder.Property(refreshToken => refreshToken.TokenHash)
            .IsRequired();

        // Único: é a forma de localizar o token apresentado no refresh/logout
        // (Fatia 2) — sem salt de propósito (ver RefreshToken.TokenHash).
        builder.HasIndex(refreshToken => refreshToken.TokenHash)
            .IsUnique();

        // Usado para revogar a família inteira em caso de reuso suspeito
        // (Fatia 2, ADR 0009) — não exclusivo, uma família tem vários tokens.
        builder.HasIndex(refreshToken => refreshToken.FamilyId);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(refreshToken => refreshToken.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
