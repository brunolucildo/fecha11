using Fecha11.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Api.Presentation.Controllers;

/// <summary>
/// Health-check de ponta a ponta (Fatia 3, `.plans/0001-project-foundation-plan.md`,
/// R5/R6). Mora em <c>Fecha11.Api</c> (não em um módulo) porque é infraestrutura
/// transversal do host, não regra de negócio — ver `.docs/DEVELOPMENT.md`.
///
/// Controller fino de propósito: a única "regra" é checar a conexão real com o
/// banco e traduzir o resultado em um contrato HTTP. Não há abstração extra
/// (Application/Domain) porque não há regra de negócio nenhuma aqui — "sem
/// abstração especulativa" (`.docs/DEVELOPMENT.md`).
/// </summary>
[ApiController]
[Route("api/v1/health")]
public sealed class HealthController(Fecha11DbContext dbContext, ILogger<HealthController> logger)
    : ControllerBase
{
    /// <summary>
    /// Caminho feliz: 200 com payload indicando o banco conectado.
    /// Caminho de erro: 503 + Problem Details (RFC 7807, `.docs/API.md`) —
    /// nunca um 500 genérico ou uma exceção não tratada.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(HealthCheckResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var databaseIsReachable = await TryCanConnectAsync(cancellationToken);

        if (!databaseIsReachable)
        {
            return Problem(
                type: "https://fecha11.app/errors/database-unavailable",
                title: "Banco de dados indisponível",
                detail: "Não foi possível conectar ao banco de dados neste momento.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Ok(new HealthCheckResponse(Status: "healthy", Database: "connected"));
    }

    /// <summary>
    /// `Database.CanConnectAsync` já retorna <c>false</c> em boa parte das falhas,
    /// mas algumas (timeout de rede, host inexistente) lançam exceção em vez de
    /// retornar <c>false</c>. Tratamos as duas formas como "banco indisponível"
    /// — nunca deixamos a exceção vazar como 500 genérico (`.docs/API.md`).
    /// </summary>
    private async Task<bool> TryCanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await dbContext.Database.CanConnectAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health-check: falha ao conectar ao banco de dados.");
            return false;
        }
    }
}

/// <summary>Payload de sucesso do health-check. Formato simples, decisão desta fatia.</summary>
public sealed record HealthCheckResponse(string Status, string Database);
