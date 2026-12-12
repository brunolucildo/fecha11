using Fecha11.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Notifications.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="Notification"/> (spec 0018), aplicada
/// pelo host via <c>ApplyConfigurationsFromAssembly</c>. O FK para
/// <c>AspNetUsers</c> fica só no host.
/// </summary>
public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public const string DedupeIndexName = "UX_Notifications_UserId_Type_DedupeKey";

    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");

        builder.HasKey(notification => notification.Id);

        builder.Property(notification => notification.Id).ValueGeneratedNever();

        builder.Property(notification => notification.Type).HasMaxLength(64).IsRequired();

        builder.Property(notification => notification.PayloadJson).HasColumnType("jsonb").IsRequired();

        builder.Property(notification => notification.DedupeKey).HasMaxLength(128);

        builder.Property(notification => notification.EmailStatus)
            .HasConversion<short>()
            .HasDefaultValue(NotificationEmailStatus.None);

        builder.Property(notification => notification.EmailAttempts).HasDefaultValue((short)0);

        builder.Property(notification => notification.PushStatus)
            .HasConversion<short>()
            .HasDefaultValue(NotificationPushStatus.None);

        builder.Property(notification => notification.PushAttempts).HasDefaultValue((short)0);

        builder.HasIndex(notification => notification.CreatedAt)
            .HasDatabaseName("IX_Notifications_PushOutbox")
            .HasFilter("\"PushStatus\" IN (1, 2)");

        builder.HasIndex(notification => notification.CreatedAt)
            .HasDatabaseName("IX_Notifications_EmailOutbox")
            .HasFilter("\"EmailStatus\" IN (1, 2)");

        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt, notification.Id })
            .IsDescending(false, true, true);

        builder.HasIndex(notification => notification.UserId)
            .HasDatabaseName("IX_Notifications_UserId_Unread")
            .HasFilter("\"ReadAt\" IS NULL");

        builder.HasIndex(notification => new { notification.UserId, notification.Type, notification.DedupeKey })
            .IsUnique()
            .HasDatabaseName(DedupeIndexName)
            .HasFilter("\"DedupeKey\" IS NOT NULL");
    }
}
