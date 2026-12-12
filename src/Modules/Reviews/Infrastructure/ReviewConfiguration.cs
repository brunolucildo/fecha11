using Fecha11.Modules.Reviews.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Reviews.Infrastructure;

/// <summary>Configuração EF Core de <see cref="Review"/> (spec 0021).</summary>
public sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public const int MaxCommentLength = 500;
    public const string UniqueIndexName = "UX_Reviews_OccurrenceId_AuthorId";
    public const string RatingCheckName = "CK_Reviews_Rating";

    public void Configure(EntityTypeBuilder<Review> builder)
    {
        builder.ToTable("Reviews", table => table.HasCheckConstraint(RatingCheckName, "\"Rating\" BETWEEN 1 AND 5"));

        builder.HasKey(review => review.Id);
        builder.Property(review => review.Id).ValueGeneratedNever();

        builder.Property(review => review.Comment).HasMaxLength(MaxCommentLength);

        // Índice único NÃO parcial: o `ON CONFLICT (OccurrenceId, AuthorId)` do upsert precisa casar com ele.
        builder.HasIndex(review => new { review.OccurrenceId, review.AuthorId })
            .IsUnique()
            .HasDatabaseName(UniqueIndexName);

        // Média por organizador. Sem `INCLUDE (Rating)`: isso exige o provider Npgsql, que os
        // módulos não referenciam (ADR 0007/0008); o custo é irrelevante nesta escala.
        builder.HasIndex(review => review.OrganizerId)
            .HasDatabaseName("IX_Reviews_OrganizerId");
    }
}
