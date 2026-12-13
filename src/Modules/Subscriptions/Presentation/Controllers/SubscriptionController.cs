using System.Security.Claims;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Subscriptions.Presentation.Controllers;

public sealed record SubscriptionResponse(
    bool Enabled,
    string Status,
    bool Entitled,
    bool CancelAtPeriodEnd,
    DateTimeOffset? CurrentPeriodEnd,
    int FreeMatchLimit,
    string? PlanPriceLabel);

public sealed record CheckoutResponse(string CheckoutUrl);

/// <summary>Assinatura do organizador (spec 0029, ADR 0033). Nunca devolve ids do gateway.</summary>
[ApiController]
[Route("api/v1/me/subscription")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class SubscriptionController(SubscriptionUseCases useCases) : ControllerBase
{
    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    [ProducesResponseType(typeof(SubscriptionResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var view = await useCases.GetAsync(CurrentUserId, cancellationToken);
        return Ok(new SubscriptionResponse(
            view.Enabled, view.Status, view.Entitled, view.CancelAtPeriodEnd, view.CurrentPeriodEnd, view.FreeMatchLimit, view.PlanPriceLabel));
    }

    [HttpPost("checkout")]
    [EnableRateLimiting(RateLimiterPolicyNames.SubscriptionActions)]
    [ProducesResponseType(typeof(CheckoutResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Checkout(CancellationToken cancellationToken)
    {
        var (outcome, url) = await useCases.CheckoutAsync(CurrentUserId, cancellationToken);
        return outcome switch
        {
            SubscriptionOutcome.Ok => Ok(new CheckoutResponse(url!)),
            SubscriptionOutcome.AlreadySubscribed => Problem(
                type: "https://fecha11.app/errors/already-subscribed",
                title: "Você já é assinante.",
                detail: "A assinatura já está em vigor.",
                statusCode: StatusCodes.Status409Conflict),
            _ => Unavailable(),
        };
    }

    [HttpPost("cancel")]
    [EnableRateLimiting(RateLimiterPolicyNames.SubscriptionActions)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Cancel(CancellationToken cancellationToken)
    {
        var outcome = await useCases.CancelAsync(CurrentUserId, cancellationToken);
        return outcome switch
        {
            SubscriptionOutcome.Ok => NoContent(),
            SubscriptionOutcome.NoActiveSubscription => Problem(
                type: "https://fecha11.app/errors/no-active-subscription",
                title: "Você não tem uma assinatura ativa.",
                detail: "Não há assinatura em vigor para cancelar.",
                statusCode: StatusCodes.Status409Conflict),
            _ => Unavailable(),
        };
    }

    private ObjectResult Unavailable() => Problem(
        type: "https://fecha11.app/errors/billing-unavailable",
        title: "Assinatura indisponível.",
        detail: "A assinatura de organizador não está disponível no momento.",
        statusCode: StatusCodes.Status503ServiceUnavailable);
}
