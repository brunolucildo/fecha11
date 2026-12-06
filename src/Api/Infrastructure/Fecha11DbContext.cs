using Microsoft.EntityFrameworkCore;

namespace Fecha11.Api.Infrastructure;

/// <summary>
/// DbContext mínimo desta fatia: prova a conexão real com o Postgres e habilita
/// a extensão PostGIS (ADR 0001). Não contém nenhum <see cref="DbSet{TEntity}"/>
/// porque nenhuma entidade de domínio foi criada ainda — isso é fora de escopo
/// desta fatia (ver `.specs/0001-project-foundation.md`, seção 8).
/// </summary>
public sealed class Fecha11DbContext(DbContextOptions<Fecha11DbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");
    }
}
