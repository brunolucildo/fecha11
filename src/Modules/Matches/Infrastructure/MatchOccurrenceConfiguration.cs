using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="MatchOccurrence"/>, aplicada pelo host
/// via <c>ApplyConfigurationsFromAssembly</c>. FK para <see cref="Match"/> é
/// interna ao módulo Matches (mesmo padrão de <c>UserPreference</c> →
/// <c>UserProfile</c> na spec 0005) — <c>DeleteBehavior.Cascade</c>:
/// ocorrência não existe sem a partida.
/// </summary>
public sealed class MatchOccurrenceConfiguration : IEntityTypeConfiguration<MatchOccurrence>
{
    public void Configure(EntityTypeBuilder<MatchOccurrence> builder)
    {
        builder.ToTable("MatchOccurrences");

        builder.HasKey(occurrence => occurrence.Id);

        builder.Property(occurrence => occurrence.Id).ValueGeneratedNever();

        builder.HasOne<Match>()
            .WithMany()
            .HasForeignKey(occurrence => occurrence.MatchId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
