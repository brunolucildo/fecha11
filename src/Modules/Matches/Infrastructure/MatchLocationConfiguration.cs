using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Configuração EF Core de <see cref="MatchLocation"/>, aplicada pelo host via
/// <c>ApplyConfigurationsFromAssembly</c>. 1–1 por <c>Id</c> compartilhado com
/// <see cref="Match"/> (mesmo padrão de <c>UserProfile</c>) — FK interna ao
/// módulo Matches. <c>Coordinates</c> é <c>geography(point, 4326)</c>, não
/// <c>geometry</c> (plain): necessário para cálculo correto de
/// distância/raio quando a spec 0008 precisar disso.
/// </summary>
public sealed class MatchLocationConfiguration : IEntityTypeConfiguration<MatchLocation>
{
    public void Configure(EntityTypeBuilder<MatchLocation> builder)
    {
        builder.ToTable("MatchLocations");

        builder.HasKey(location => location.Id);

        // Mesmo Guid de Match.Id — nunca gerado pelo banco.
        builder.Property(location => location.Id).ValueGeneratedNever();

        builder.Property(location => location.AddressStreet).IsRequired().HasMaxLength(200);
        builder.Property(location => location.AddressNeighborhood).IsRequired().HasMaxLength(100);
        builder.Property(location => location.AddressCity).IsRequired().HasMaxLength(100);
        builder.Property(location => location.AddressState).IsRequired().HasMaxLength(2);
        builder.Property(location => location.AddressZipCode).IsRequired().HasMaxLength(8);

        builder.Property(location => location.Coordinates)
            .HasColumnType("geography (point, 4326)")
            .IsRequired();

        builder.HasOne<Match>()
            .WithOne()
            .HasForeignKey<MatchLocation>(location => location.Id)
            .OnDelete(DeleteBehavior.Cascade);

        // R3, spec 0008 (fatia 1b): índice espacial GiST — sem ele,
        // IsWithinDistance (ST_DWithin) faria full scan. DATA.md já previa
        // como "crítico"; 0007 adiou por não ter consumidor ainda.
        //
        // `.HasAnnotation("Npgsql:IndexMethod", "gist")` em vez do açúcar
        // sintático `.HasMethod("gist")` (extensão Fluent API específica do
        // pacote `Npgsql.EntityFrameworkCore.PostgreSQL`, indisponível aqui):
        // `HasAnnotation` genérico já vem de `Microsoft.EntityFrameworkCore.Relational`
        // (já referenciado pelo módulo) — mesma annotation que `.HasMethod`
        // seta por baixo (confirmado pela migration gerada:
        // `.Annotation("Npgsql:IndexMethod", "gist")`), sem exigir uma
        // dependência nova do provider concreto no módulo (achado do
        // Advisor).
        builder.HasIndex(location => location.Coordinates).HasAnnotation("Npgsql:IndexMethod", "gist");
    }
}
