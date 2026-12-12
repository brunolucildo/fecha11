using Fecha11.Modules.Reservations.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Reservations.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="MatchReservation"/> (spec 0010), aplicada
/// pelo host via <c>ApplyConfigurationsFromAssembly</c>. Os FKs para
/// <c>MatchOccurrences</c> e <c>AspNetUsers</c> ficam só no host
/// (<c>CrossModuleRelationships</c>), nunca aqui.
/// </summary>
public sealed class MatchReservationConfiguration : IEntityTypeConfiguration<MatchReservation>
{
    /// <summary>Nome do índice único parcial; filtrado por <c>PostgresException</c> na fatia 1b (D6).</summary>
    public const string ActiveReservationIndexName = "UX_MatchReservations_UserId_OccurrenceId_Active";

    public void Configure(EntityTypeBuilder<MatchReservation> builder)
    {
        builder.ToTable("MatchReservations");

        builder.HasKey(reservation => reservation.Id);

        builder.Property(reservation => reservation.Id).ValueGeneratedNever();

        // Texto com tamanho máximo (não int): legível no banco e usado pelo
        // filtro do índice parcial abaixo.
        builder.Property(reservation => reservation.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        // Spec 0028: o default 'Pending' existe só na migration (backfill das linhas antigas).
        builder.Property(reservation => reservation.PaymentStatus)
            .HasConversion<string>()
            .HasMaxLength(10)
            .IsRequired();

        // R4: no máximo uma reserva ativa (Pending/Confirmed) por usuário e
        // ocorrência; Rejected/Cancelled/Removed não bloqueiam nova reserva (0011).
        builder.HasIndex(reservation => new { reservation.UserId, reservation.OccurrenceId })
            .IsUnique()
            .HasDatabaseName(ActiveReservationIndexName)
            .HasFilter("\"Status\" IN ('Pending', 'Confirmed')");

        builder.HasIndex(reservation => new { reservation.OccurrenceId, reservation.Status });
    }
}
