using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Api.Tests.Authorization;

/// <summary>
/// Fábrica da Fatia 3 (R7, spec 0002): registra <see cref="TestAuthHandler"/>
/// como esquema de autenticação e descobre
/// <see cref="EmailVerifiedProbeController"/> via <c>AddApplicationPart</c> —
/// ambos só existem neste assembly de teste, nunca num host de produção.
/// </summary>
public sealed class AuthorizationGateTestFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Mesma razão das demais fábricas de teste desta spec: sem isto, o
        // servidor do Hangfire ficaria fazendo polling no Postgres durante a
        // suíte inteira.
        builder.UseSetting("Hangfire:StartServer", "false");

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

            services.AddControllers()
                .AddApplicationPart(typeof(EmailVerifiedProbeController).Assembly);
        });
    }
}
