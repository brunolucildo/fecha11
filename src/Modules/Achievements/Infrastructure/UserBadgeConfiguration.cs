using Fecha11.Modules.Achievements.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Achievements.Infrastructure;

/// <summary>Configuração EF Core de <see cref="UserBadge"/> (spec 0023).</summary>
public sealed class UserBadgeConfiguration : IEntityTypeConfiguration<UserBadge>
{
    public const string UniqueIndexName = "UX_UserBadges_UserId_BadgeId";

    public void Configure(EntityTypeBuilder<UserBadge> builder)
    {
        builder.ToTable("UserBadges");

        builder.HasKey(badge => badge.Id);
        builder.Property(badge => badge.Id).ValueGeneratedNever();
        builder.Property(badge => badge.BadgeId).IsRequired().HasMaxLength(BadgeCatalog.MaxIdLength);

        // Índice único NÃO parcial: o `ON CONFLICT (UserId, BadgeId)` da concessão precisa casar com ele (R3).
        builder.HasIndex(badge => new { badge.UserId, badge.BadgeId })
            .IsUnique()
            .HasDatabaseName(UniqueIndexName);
    }
}
