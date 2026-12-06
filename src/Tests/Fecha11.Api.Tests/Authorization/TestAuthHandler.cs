using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fecha11.Api.Tests.Authorization;

/// <summary>
/// Esquema de autenticação só deste assembly de teste (Fatia 3 da spec 0002,
/// R7): autentica qualquer requisição que traga o header
/// <see cref="TestUserIdHeader"/> como o usuário de teste identificado por
/// esse id — sem senha, sem JWT, só para simular "existe alguém autenticado"
/// e provar o gate de acesso (<c>Policies.EmailVerified</c>) de ponta a
/// ponta. Nunca registrado num host de produção.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string TestUserIdHeader = "X-Test-User-Id";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(TestUserIdHeader, out var values) ||
            !Guid.TryParse(values.ToString(), out _))
        {
            // Sem header (ou valor inválido): requisição anônima — o
            // middleware de autorização trata como não autenticada.
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // `ClaimTypes.NameIdentifier` é o mesmo claim que
        // `UserManager<TUser>.GetUserAsync` lê por padrão
        // (`IdentityOptions.ClaimsIdentity.UserIdClaimType`) — é assim que
        // `EmailVerifiedHandler` encontra o `ApplicationUser` real a partir
        // do principal de teste.
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, values.ToString()) };
        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
