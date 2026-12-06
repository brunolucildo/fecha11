using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Identity.Infrastructure.Authorization;

/// <summary>
/// Substitui o <see cref="IAuthorizationMiddlewareResultHandler"/> default do
/// ASP.NET Core (R7, spec 0002) só para customizar a resposta quando a falha
/// é a policy <c>EmailVerified</c> (<see cref="EmailVerifiedRequirement"/> não
/// satisfeito): devolve <c>403</c> com Problem Details
/// (<c>type: https://fecha11.app/errors/email-not-verified</c>) em vez do
/// <c>403</c> vazio padrão. Qualquer outro caso (ex. <c>401</c> sem
/// autenticação, ou falha de outra policy) é delegado ao handler default —
/// esta classe não reescreve a lógica de autorização.
/// </summary>
public sealed class ProblemDetailsAuthorizationMiddlewareResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _defaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        var isEmailNotVerifiedFailure = authorizeResult is { Forbidden: true, AuthorizationFailure.FailedRequirements: var failedRequirements }
            && failedRequirements.OfType<EmailVerifiedRequirement>().Any();

        if (!isEmailNotVerifiedFailure)
        {
            await _defaultHandler.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;

        var problemDetailsService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problemDetailsService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Type = "https://fecha11.app/errors/email-not-verified",
                Title = "E-mail não verificado",
                Detail = "Confirme seu e-mail para acessar este recurso.",
                Status = StatusCodes.Status403Forbidden,
            },
        });
    }
}
