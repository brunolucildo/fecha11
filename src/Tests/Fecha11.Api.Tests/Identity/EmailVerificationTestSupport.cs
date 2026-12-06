using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fábrica da Fatia 2 (verificação de e-mail): ambiente configurável (para
/// provar o comportamento fora de Development), servidor do Hangfire
/// desligado (ver <see cref="CapturingRegistrationFactory"/>) e, quando
/// <paramref name="resendApiKey"/> é informado, <c>RESEND_API_KEY</c> em
/// memória (sobrescreve variável de ambiente da máquina, deixando o teste
/// determinístico).
/// </summary>
public sealed class VerificationTestFactory(string environment, string? resendApiKey) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting (e não ConfigureAppConfiguration): as configurações do
        // WebApplicationFactory não chegam ao builder.Configuration do Program
        // em hosts minimalistas — confirmado pelo teste de fail-closed.
        builder.UseEnvironment(environment);
        builder.UseSetting("Hangfire:StartServer", "false");
        if (resendApiKey is not null)
        {
            builder.UseSetting("RESEND_API_KEY", resendApiKey);
        }
    }
}

public static class VerificationTestHelpers
{
    public const string ValidPassword = "Senha-Forte#2026-A1";

    public static string UniqueEmail(string prefix = "verif") =>
        $"{prefix}.{Guid.NewGuid():N}@exemplo.com";

    /// <summary>
    /// Executa o job de envio diretamente (sem polling do Hangfire), resolvido
    /// pelo DI do host de teste — gera o token e grava o link no fake sender.
    /// </summary>
    public static async Task RunSendVerificationJobAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<SendVerificationEmailJob>(scope.ServiceProvider);
        await job.ExecuteAsync(userId, CancellationToken.None);
    }

    /// <summary>Último link capturado pelo fake sender para o e-mail (lido do singleton, não via HTTP).</summary>
    public static string GetLastLink(WebApplicationFactory<Program> factory, string email)
    {
        var sender = factory.Services.GetRequiredService<FakeVerificationEmailSender>();
        Assert.True(sender.TryGetLastLink(email, out var link), $"Nenhum link capturado para {email}.");
        return link;
    }

    public static (Guid UserId, string Token) ParseLink(string link)
    {
        var uri = new Uri(link);
        var query = QueryHelpers.ParseQuery(uri.Query);
        return (Guid.Parse(query["userId"]!), query["token"]!);
    }

    public static async Task<string> ReadSecurityStampAsync(WebApplicationFactory<Program> factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedUserName == email.ToUpperInvariant());
        return user.SecurityStamp!;
    }

    public static async Task<bool> IsEmailConfirmedAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        return user.EmailConfirmed;
    }
}
