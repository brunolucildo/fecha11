using System.Security.Claims;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Infrastructure;
using Fecha11.Modules.Notifications.Infrastructure.PushSending;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Notifications.Presentation.Controllers;

/// <summary>
/// Assinaturas de Web Push do próprio usuário (spec 0020, R1/R4/R5). <c>userId</c> sempre do claim
/// do JWT. O endpoint vai no <b>corpo</b> (nunca na query: iria para logs de acesso) e nunca é
/// devolvido nem logado: é um segredo de capacidade.
/// </summary>
[ApiController]
[Route("api/v1/me/push")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class MyPushController(
    PushSubscriptionUseCases useCases,
    PushSubscriptionValidator validator,
    PushOptions options) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>Chave pública VAPID, usada pelo navegador em <c>pushManager.subscribe</c>.</summary>
    [HttpGet("public-key")]
    [ProducesResponseType(typeof(PushPublicKeyResponse), StatusCodes.Status200OK)]
    public IActionResult GetPublicKey() => Ok(new PushPublicKeyResponse(options.PublicKey));

    [HttpPut("subscription")]
    [EnableRateLimiting(RateLimiterPolicyNames.PushSubscriptions)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> PutSubscription([FromBody] PushSubscriptionRequest? request, CancellationToken cancellationToken)
    {
        if (request is null
            || !validator.IsAllowedEndpoint(request.Endpoint)
            || !PushSubscriptionValidator.AreValidKeys(request.Keys?.P256dh, request.Keys?.Auth))
        {
            return Problem(
                type: "https://fecha11.app/errors/invalid-push-subscription",
                title: "Assinatura de push inválida",
                detail: "O endpoint ou as chaves da assinatura de push não são válidos para este serviço.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        await useCases.UpsertAsync(CurrentUserId, request.Endpoint!, request.Keys!.P256dh!, request.Keys.Auth!, cancellationToken);
        return Ok();
    }

    [HttpDelete("subscription")]
    [EnableRateLimiting(RateLimiterPolicyNames.PushSubscriptions)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> DeleteSubscription([FromBody] PushUnsubscribeRequest? request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request?.Endpoint) && request.Endpoint.Length <= PushSubscriptionValidator.MaxEndpointLength)
        {
            await useCases.DeleteAsync(CurrentUserId, request.Endpoint, cancellationToken);
        }

        return NoContent();
    }
}

public sealed record PushPublicKeyResponse(string PublicKey);

public sealed record PushKeysRequest(string? P256dh, string? Auth);

public sealed record PushSubscriptionRequest(string? Endpoint, PushKeysRequest? Keys);

public sealed record PushUnsubscribeRequest(string? Endpoint);
