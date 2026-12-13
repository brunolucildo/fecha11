using Fecha11.Modules.Subscriptions.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Subscriptions.Infrastructure;

public sealed class OrganizerSubscriptionConfiguration : IEntityTypeConfiguration<OrganizerSubscription>
{
    public void Configure(EntityTypeBuilder<OrganizerSubscription> builder)
    {
        builder.ToTable("OrganizerSubscriptions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(s => s.GatewayCustomerId).HasMaxLength(200).IsRequired();
        builder.Property(s => s.GatewaySubscriptionId).HasMaxLength(200).IsRequired();
        builder.HasIndex(s => s.UserId).IsUnique().HasDatabaseName("UX_OrganizerSubscriptions_UserId");
        builder.HasIndex(s => s.GatewaySubscriptionId).IsUnique().HasDatabaseName("UX_OrganizerSubscriptions_GatewaySubscriptionId");
    }
}

public sealed class BillingWebhookEventConfiguration : IEntityTypeConfiguration<BillingWebhookEvent>
{
    /// <summary>Nome da PK; a violação dela no insert significa evento repetido (webhook idempotente).</summary>
    public const string PrimaryKeyName = "PK_BillingWebhookEvents";

    public void Configure(EntityTypeBuilder<BillingWebhookEvent> builder)
    {
        builder.ToTable("BillingWebhookEvents");
        builder.HasKey(e => e.EventId).HasName(PrimaryKeyName);
        builder.Property(e => e.EventId).HasMaxLength(200);
    }
}
