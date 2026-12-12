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
///
/// <paramref name="jwtSigningKey"/> (spec 0003/ADR 0009): o fail-closed de
/// <c>JWT_SIGNING_KEY</c> em <c>Program.cs</c> (mesmo padrão do
/// <c>RESEND_API_KEY</c>) passou a exigir essa variável fora de Development —
/// sem este parâmetro, os testes desta fábrica que sobem o host como
/// <c>"Production"</c> (ex. <c>Host_fails_to_start_outside_development_without_resend_api_key</c>,
/// <c>Dev_last_email_route_is_not_mapped_outside_development</c>) quebrariam
/// pelo motivo errado (chave de JWT ausente), não pelo que de fato testam
/// (Resend). Quando não informado pelo chamador, usa
/// <see cref="VerificationTestHelpers.DefaultTestJwtSigningKey"/> (32+ bytes,
/// valor fixo de teste, não um segredo real) — o comportamento dos testes
/// existentes (que não passam este parâmetro) não muda.
/// </summary>
/// <paramref name="authEndpointsPermitLimit"/> (spec 0003, Fatia 1): o
/// <c>PermitLimit</c> de <c>RateLimiting:AuthEndpoints</c> virou configurável
/// (<c>appsettings.Development.json</c> sobe para 100). Testes que dependem de
/// um limite específico (ex. "a 6ª requisição é rejeitada") informam o valor
/// explicitamente aqui, em vez de depender do default de Development. Quando
/// não informado, o <c>appsettings</c> do ambiente continua valendo.
/// </summary>
/// <paramref name="googleMapsApiKey"/> (spec 0006): o fail-closed de
/// <c>GOOGLE_MAPS_API_KEY</c> em <c>Program.cs</c> (mesmo padrão do
/// <c>RESEND_API_KEY</c>/<c>JWT_SIGNING_KEY</c>) passou a exigir essa variável
/// fora de Development — sem este parâmetro, os testes desta fábrica que
/// sobem o host como <c>"Production"</c> quebrariam pelo motivo errado (chave
/// do Google Maps ausente), não pelo que de fato testam. Quando não
/// informado pelo chamador, usa
/// <see cref="VerificationTestHelpers.DefaultTestGoogleMapsApiKey"/> (valor
/// fixo de teste, não um segredo real) — o comportamento dos testes
/// existentes (que não passam este parâmetro) não muda.
/// </summary>
public sealed class VerificationTestFactory(
    string environment,
    string? resendApiKey,
    string? jwtSigningKey = null,
    int? authEndpointsPermitLimit = null,
    string? googleMapsApiKey = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting (e não ConfigureAppConfiguration): as configurações do
        // WebApplicationFactory não chegam ao builder.Configuration do Program
        // em hosts minimalistas — confirmado pelo teste de fail-closed.
        builder.UseEnvironment(environment);
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", jwtSigningKey ?? VerificationTestHelpers.DefaultTestJwtSigningKey);
        builder.UseSetting(
            "GOOGLE_MAPS_API_KEY",
            googleMapsApiKey ?? VerificationTestHelpers.DefaultTestGoogleMapsApiKey);
        if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
        {
            builder.UseSetting("FRONTEND_URL", VerificationTestHelpers.DefaultTestFrontendUrl);
            VerificationTestHelpers.UseDefaultSupabaseSettings(builder);
            VerificationTestHelpers.UseDefaultVapidSettings(builder);
        }

        if (resendApiKey is not null)
        {
            builder.UseSetting("RESEND_API_KEY", resendApiKey);
        }

        if (authEndpointsPermitLimit is not null)
        {
            builder.UseSetting("RateLimiting:AuthEndpoints:PermitLimit", authEndpointsPermitLimit.Value.ToString());
        }
    }
}

public static class VerificationTestHelpers
{
    public const string ValidPassword = "Senha-Forte#2026-A1";

    /// <summary>
    /// Chave de teste fixa (32+ bytes UTF-8, não um segredo real) usada por
    /// <see cref="VerificationTestFactory"/> quando o chamador não informa
    /// <c>jwtSigningKey</c> — só para satisfazer o fail-closed de
    /// <c>JWT_SIGNING_KEY</c> (spec 0003/ADR 0009) sem afetar o que cada
    /// teste de fato verifica.
    /// </summary>
    public const string DefaultTestJwtSigningKey = "fecha11-test-only-jwt-signing-key-32-bytes-minimum";

    /// <summary>
    /// Chave de teste fixa (não uma credencial real) usada por
    /// <see cref="VerificationTestFactory"/> quando o chamador não informa
    /// <c>googleMapsApiKey</c> — só para satisfazer o fail-closed de
    /// <c>GOOGLE_MAPS_API_KEY</c> (spec 0006) sem afetar o que cada teste de
    /// fato verifica. Os testes de integração de Matches usam
    /// <c>FakeAddressGeocoder</c> (Development) ou um stub próprio via
    /// <c>ConfigureTestServices</c>, nunca chamam o Google de verdade.
    /// </summary>
    public const string DefaultTestGoogleMapsApiKey = "fecha11-test-only-google-maps-api-key";

    /// <summary>
    /// Valores de teste (não credenciais reais) das variáveis <c>SUPABASE_*</c>, só para
    /// satisfazer o fail-closed do Supabase Storage (spec 0015) em hosts "Production".
    /// </summary>
    public static void UseDefaultSupabaseSettings(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("SUPABASE_URL", "https://fecha11-test.supabase.test");
        builder.UseSetting("SUPABASE_STORAGE_KEY", "fecha11-test-only-supabase-storage-key");
        builder.UseSetting("SUPABASE_STORAGE_BUCKET", "match-covers");
    }

    /// <summary>Par VAPID de teste (só para hosts "Production" dos testes; o mesmo par de DEV, sem valor secreto).</summary>
    public static void UseDefaultVapidSettings(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("VAPID_PUBLIC_KEY", DefaultTestVapidPublicKey);
        builder.UseSetting("VAPID_PRIVATE_KEY", DefaultTestVapidPrivateKey);
        builder.UseSetting("VAPID_SUBJECT", "mailto:test@fecha11.test");
    }

    public const string DefaultTestVapidPublicKey = "BHb6ESLXpwWa0mEXS_GdLVL-AzetLQ9VVlvqhEKbSnrClX1tFBBtalJFpHCGTqhhJkucc0_bsr9jtJUzhs982pE";

    public const string DefaultTestVapidPrivateKey = "YpdpNvGMX1-ci2uIbKvZMCfAxkJTq1ZbTeXHqJ_PxAA";

    /// <summary>URL de front de teste (https, sem barra final) para satisfazer o fail-closed de <c>FRONTEND_URL</c> (spec 0019).</summary>
    public const string DefaultTestFrontendUrl = "https://fecha11.test";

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
