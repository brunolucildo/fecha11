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

        // Índice B-tree comum (não GiST — isso é só para a coluna geográfica
        // de MatchLocation, fatia 1b de 0008) sobre StartsAt: já previsto
        // como "crítico" em DATA.md para o filtro base `StartsAt > now` e a
        // ordenação `soon`, usado desde 0007 mas nunca criado; também usado
        // pelo filtro `startsOnDate` (R10, spec 0008, fatia 1a).
        builder.HasIndex(occurrence => occurrence.StartsAt);
    }
}
