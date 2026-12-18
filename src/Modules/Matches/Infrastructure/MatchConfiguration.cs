using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="Match"/>, aplicada pelo host via
/// <c>ApplyConfigurationsFromAssembly</c>. FK cross-módulo
/// (<c>OrganizerId</c> → <c>AspNetUsers.Id</c>) é declarada só pelo host em
/// <c>CrossModuleRelationships.cs</c> (ADR 0008) — nenhuma navegação para
/// <c>ApplicationUser</c> aqui. FKs para <see cref="SportCategory"/>/
/// <see cref="CompetitionLevel"/> são internas ao módulo Matches.
/// </summary>
public sealed class MatchConfiguration : IEntityTypeConfiguration<Match>
{
    public void Configure(EntityTypeBuilder<Match> builder)
    {
        builder.ToTable("Matches");

        builder.HasKey(match => match.Id);

        // Gerado em código (Guid.NewGuid()), nunca pelo banco.
        builder.Property(match => match.Id).ValueGeneratedNever();

        builder.Property(match => match.Name).IsRequired().HasMaxLength(100);
        builder.Property(match => match.Description).HasMaxLength(2000);
        builder.Property(match => match.SportCategoryId).IsRequired().HasMaxLength(50);
        builder.Property(match => match.CompetitionLevelId).IsRequired().HasMaxLength(50);
        builder.Property(match => match.PricePerParticipant).HasPrecision(10, 2);
        builder.Property(match => match.AdditionalInstructions).HasMaxLength(500);

        // Capa (spec 0015, ADR 0023): origem em texto (legível e imune a
        // reordenação do enum), chave do objeto e place_id do Google.
        builder.Property(match => match.CoverImageSource)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(MatchCoverImageSource.None);
        builder.Property(match => match.CoverImageKey).HasMaxLength(200);
        builder.Property(match => match.CoverPlaceId).HasMaxLength(300);
        builder.Property(match => match.PlaceImageUsed).IsRequired().HasDefaultValue(false);

        // Código do link compartilhável (spec 0038): único; o índice é a rede de
        // segurança do gerador contra corrida.
        builder.Property(match => match.ShareCode).IsRequired().HasMaxLength(ShareCodeGenerator.Length);
        builder.HasIndex(match => match.ShareCode).IsUnique();

        builder.HasOne<SportCategory>()
            .WithMany()
            .HasForeignKey(match => match.SportCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CompetitionLevel>()
            .WithMany()
            .HasForeignKey(match => match.CompetitionLevelId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
