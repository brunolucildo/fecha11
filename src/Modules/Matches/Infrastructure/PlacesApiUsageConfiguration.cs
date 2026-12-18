using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>Configuração EF Core de <see cref="PlacesApiUsage"/>, aplicada pelo host via <c>ApplyConfigurationsFromAssembly</c>.</summary>
public sealed class PlacesApiUsageConfiguration : IEntityTypeConfiguration<PlacesApiUsage>
{
    public void Configure(EntityTypeBuilder<PlacesApiUsage> builder)
    {
        builder.ToTable("PlacesApiUsages");

        builder.HasKey(usage => new { usage.Period, usage.Kind });

        builder.Property(usage => usage.Period).IsRequired().HasMaxLength(7);
        builder.Property(usage => usage.Kind).IsRequired().HasMaxLength(16);
        builder.Property(usage => usage.Calls).IsRequired();
    }
}
