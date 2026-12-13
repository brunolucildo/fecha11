using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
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
    public const string CapacityCheckName = "CK_MatchOccurrences_Capacity";

    public void Configure(EntityTypeBuilder<MatchOccurrence> builder)
    {
        // CHECK é a última barreira da trava de capacidade (spec 0010, D2):
        // mesmo que o UPDATE condicional falhe, o banco nunca aceita
        // confirmados acima da capacidade.
        builder.ToTable("MatchOccurrences", table => table.HasCheckConstraint(
            CapacityCheckName,
            "\"ExternalConfirmedCount\" >= 0 AND \"ConfirmedCount\" >= 0 AND \"ConfirmedCount\" + \"ExternalConfirmedCount\" <= \"TotalCapacity\""));

        builder.HasKey(occurrence => occurrence.Id);

        builder.Property(occurrence => occurrence.Id).ValueGeneratedNever();

        // D8: ConfirmedCount é gravado só no INSERT (o 1 da criação); nenhuma
        // entidade rastreada consegue sobrescrevê-lo num UPDATE — só o
        // contrato IOccurrenceSeatGate (SQL condicional) o altera depois.
        builder.Property(occurrence => occurrence.ConfirmedCount)
            .HasDefaultValue(0)
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);

        // ExternalConfirmedCount NÃO usa Ignore (ADR 0036): capacidade e externos
        // vão no mesmo UPDATE do SaveChanges, para o CHECK da soma nunca ser
        // violado por ordem de comandos. A trava de reserva não o toca.
        builder.Property(occurrence => occurrence.ExternalConfirmedCount)
            .HasDefaultValue(0);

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
