using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="SportCategory"/>, aplicada pelo host via
/// <c>ApplyConfigurationsFromAssembly</c> (ver <c>Fecha11DbContext</c>). Seed
/// fixo (R1): as 3 categorias existem assim que o banco é migrado.
/// </summary>
public sealed class SportCategoryConfiguration : IEntityTypeConfiguration<SportCategory>
{
    public void Configure(EntityTypeBuilder<SportCategory> builder)
    {
        builder.ToTable("SportCategories");

        builder.HasKey(category => category.Id);

        builder.Property(category => category.Id).HasMaxLength(50);
        builder.Property(category => category.Name).IsRequired().HasMaxLength(100);

        builder.HasData(
            new SportCategory { Id = "Futsal", Name = "Futsal" },
            new SportCategory { Id = "Society", Name = "Society" },
            new SportCategory { Id = "Campo", Name = "Campo" });
    }
}
