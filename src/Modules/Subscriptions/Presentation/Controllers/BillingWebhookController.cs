using System.Text;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Subscriptions.Presentation.Controllers;

/// <summary>
/// Webhook do gateway de cobrança (spec 0029, A2/A3). Anônimo (a autenticação é a assinatura HMAC), corpo lido
/// bruto e com limite de tamanho, e o corpo nunca é registrado em log. Com a cobrança desligada, não existe (404).
/// </summary>
[ApiController]
[Route("api/v1/billing/webhook")]
[AllowAnonymous]
public sealed class BillingWebhookController(SubscriptionUseCases useCases, BillingOptions options) : ControllerBase
{
    private const int MaxBodyBytes = 64 * 1024;

    public const string SignatureHeader = "X-Billing-Signature";

    [HttpPost]
    [EnableRateLimiting(RateLimiterPolicyNames.BillingWebhook)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        if (Request.ContentLength is > MaxBodyBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var rawBody = await ReadBodyAsync(cancellationToken);
        if (rawBody is null)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var signature = Request.Headers[options.WebhookSignatureHeader].ToString();
        var outcome = await useCases.HandleWebhookAsync(rawBody, signature, cancellationToken);
        return outcome switch
        {
            SubscriptionOutcome.InvalidSignature => Problem(
                type: "https://fecha11.app/errors/invalid-signature",
                title: "Assinatura inválida.",
                detail: "A assinatura do webhook não confere.",
                statusCode: StatusCodes.Status400BadRequest),
            SubscriptionOutcome.GatewayUnavailable => Problem(
                type: "https://fecha11.app/errors/billing-gateway-unavailable",
                title: "Gateway de cobrança indisponível.",
                detail: "Não foi possível consultar o gateway agora. Tente reenviar o evento.",
                statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => Ok(),
        };
    }

    private async Task<string?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await Request.Body.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total > MaxBodyBytes ? null : Encoding.UTF8.GetString(buffer, 0, total);
    }
}
