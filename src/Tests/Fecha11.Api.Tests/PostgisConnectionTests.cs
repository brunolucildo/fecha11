using Npgsql;

namespace Fecha11.Api.Tests;

/// <summary>
/// Prova da Fatia 2 (`.plans/0001-project-foundation-plan.md`): o back-end
/// consegue abrir uma conexão real com o Postgres local (Docker, ver
/// `docker-compose.yml`) e a extensão PostGIS está habilitada (ADR 0001).
/// Não usa mock de banco — o objetivo é validar a conexão de verdade.
/// </summary>
public sealed class PostgisConnectionTests
{
    // Mesmas credenciais de dev local do `docker-compose.yml` (não é segredo,
    // ver `.docs/RULES.md`, seção 3). Pode ser sobrescrita por variável de
    // ambiente para rodar contra outro Postgres local.
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("FECHA11_TEST_DB_CONNECTION")
        ?? "Host=localhost;Port=5432;Database=fecha11_dev;Username=fecha11;Password=fecha11_dev_only";

    [Fact]
    public async Task Connects_to_real_postgres_and_postgis_extension_is_enabled()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM pg_extension WHERE extname = 'postgis';";

        var result = await command.ExecuteScalarAsync();

        Assert.NotNull(result);
    }
}
