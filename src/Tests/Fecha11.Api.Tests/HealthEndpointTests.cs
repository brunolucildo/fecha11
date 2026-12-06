using System.Net;
using System.Net.Http.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Presentation.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Api.Tests;

/// <summary>
/// Fatia 3 (`.plans/0001-project-foundation-plan.md`): prova de ponta a ponta
/// de <c>GET /api/v1/health</c> — caminho feliz (banco real, Postgres do
/// `docker-compose.yml`) e caminho de erro (503 + Problem Details, formato
/// de `.docs/API.md`), sem exceção não tratada vazando como 500.
/// </summary>
public sealed class HealthEndpointTests
{
    [Fact]
    public async Task Health_returns_200_with_connected_database_when_postgres_is_reachable()
    {
        // Banco real do Docker local (ver `docker-compose.yml`), connection
        // string via `dotnet user-secrets` do projeto Api (Fatia 2) — mesmo
        // caminho de configuração que o app usa fora de teste.
        // Servidor do Hangfire desligado (mesmo padrão das demais fábricas de
        // teste): sem isso ele sobe de verdade e, no shutdown do processo de
        // teste, derruba a execução com exceção do provedor EventLog.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Hangfire:StartServer", "false"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<HealthCheckResponse>();
        Assert.NotNull(payload);
        Assert.Equal("healthy", payload!.Status);
        Assert.Equal("connected", payload.Database);
    }

    [Fact]
    public async Task Health_returns_503_with_problem_details_when_postgres_is_unreachable()
    {
        // Substitui o `DbContext` real por um apontando para uma porta fechada
        // (localhost:1) — simula "banco inacessível" sem derrubar o Postgres
        // real do Docker, conforme orientação desta fatia.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.ConfigureServices(services =>
            {
                var dbContextOptionsDescriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<Fecha11DbContext>));
                if (dbContextOptionsDescriptor is not null)
                {
                    services.Remove(dbContextOptionsDescriptor);
                }

                services.AddDbContext<Fecha11DbContext>(options =>
                    options.UseNpgsql(
                        "Host=localhost;Port=1;Database=fecha11_unreachable;Username=fecha11;Password=invalid;Timeout=2;Command Timeout=2"));
            });
        });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem!.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.False(string.IsNullOrWhiteSpace(problem.Type));
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
    }
}
