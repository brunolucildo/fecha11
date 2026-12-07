using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="CompetitionLevel"/>, aplicada pelo host
/// via <c>ApplyConfigurationsFromAssembly</c>. Seed fixo (R1): as 3 níveis
/// existem assim que o banco é migrado — <c>Name</c> com acentuação correta
/// para exibição (<c>Id</c> permanece sem til, mesma grafia do enum local da
/// spec 0005).
/// </summary>
public sealed class CompetitionLevelConfiguration : IEntityTypeConfiguration<CompetitionLevel>
{
    public void Configure(EntityTypeBuilder<CompetitionLevel> builder)
    {
        builder.ToTable("CompetitionLevels");

        builder.HasKey(level => level.Id);

        builder.Property(level => level.Id).HasMaxLength(50);
        builder.Property(level => level.Name).IsRequired().HasMaxLength(100);

        builder.HasData(
            new CompetitionLevel { Id = "Recreativo", Name = "Recreativo" },
            new CompetitionLevel { Id = "Rachao", Name = "Rachão" },
            new CompetitionLevel { Id = "Campeonato", Name = "Campeonato" });
    }
}
