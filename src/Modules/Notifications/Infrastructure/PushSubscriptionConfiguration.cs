using Fecha11.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Notifications.Infrastructure;

/// <summary>Configuração EF Core de <see cref="PushSubscription"/> (spec 0020).</summary>
public sealed class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public const string EndpointIndexName = "UX_PushSubscriptions_Endpoint";

    public void Configure(EntityTypeBuilder<PushSubscription> builder)
    {
        builder.ToTable("PushSubscriptions");

        builder.HasKey(subscription => subscription.Id);
        builder.Property(subscription => subscription.Id).ValueGeneratedNever();

        builder.Property(subscription => subscription.Endpoint).HasMaxLength(2048).IsRequired();
        builder.Property(subscription => subscription.P256dh).HasMaxLength(200).IsRequired();
        builder.Property(subscription => subscription.Auth).HasMaxLength(100).IsRequired();

        builder.HasIndex(subscription => subscription.Endpoint)
            .IsUnique()
            .HasDatabaseName(EndpointIndexName);

        builder.HasIndex(subscription => new { subscription.UserId, subscription.LastSeenAt });
    }
}
