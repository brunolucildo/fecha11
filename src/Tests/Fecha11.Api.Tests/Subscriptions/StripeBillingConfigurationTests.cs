using System.Text;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Subscriptions;

/// <summary>
/// Host de configuração da cobrança (spec 0039, R1): só sobe ou falha na inicialização; nenhuma chamada de banco
/// é feita pelos casos de falha. Valores nulos não são informados (a variável fica ausente).
/// </summary>
internal sealed class StripeConfigTestFactory(
    string environment,
    string provider,
    string? secretKey,
    string? priceId,
    string? webhookSecret,
    string? planPriceLabel = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("Billing:Provider", provider);
        // Valor ausente vira vazio (e não "não definido"): senão user-secrets da máquina do dev
        // preencheriam a chave e o teste de "configuração faltando" não falharia.
        builder.UseSetting("STRIPE_SECRET_KEY", secretKey ?? string.Empty);
        builder.UseSetting("Billing:StripePriceId", priceId ?? string.Empty);
        builder.UseSetting("Billing:WebhookSecret", webhookSecret ?? string.Empty);

        if (planPriceLabel is not null)
        {
            builder.UseSetting("Billing:PlanPriceLabel", planPriceLabel);
        }
    }
}

/// <summary>Configuração da cobrança com <c>Billing:Provider=Stripe</c> (spec 0039, R1) e regressão de <c>None</c>/<c>Fake</c>.</summary>
public sealed class StripeBillingConfigurationTests
{
    private const string Marker = "SEGREDO-UNICO-123";
    private const string GoodKey = "sk_test_SEGREDO-UNICO-123";
    private const string GoodPrice = "price_SEGREDO-UNICO-123";
    private const string GoodSecret = "whsec_SEGREDO-UNICO-123";

    private static string MessageChain(Exception ex)
    {
        var builder = new StringBuilder();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            builder.AppendLine(current.GetType().Name + ": " + current.Message);
        }

        return builder.ToString();
    }

    private static Exception StripeStartupFailure(string? key, string? price, string? secret, string environment = "Development")
    {
        using var factory = new StripeConfigTestFactory(environment, "Stripe", key, price, secret);
        return Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Theory]
    [InlineData(null, GoodPrice, GoodSecret, "STRIPE_SECRET_KEY")]
    [InlineData("pk_test_SEGREDO-UNICO-123", GoodPrice, GoodSecret, "STRIPE_SECRET_KEY")]
    [InlineData("abc_SEGREDO-UNICO-123", GoodPrice, GoodSecret, "STRIPE_SECRET_KEY")]
    [InlineData(GoodKey, null, GoodSecret, "Billing:StripePriceId")]
    [InlineData(GoodKey, "abc_SEGREDO-UNICO-123", GoodSecret, "Billing:StripePriceId")]
    [InlineData(GoodKey, GoodPrice, null, "Billing:WebhookSecret")]
    [InlineData(GoodKey, GoodPrice, "abc_SEGREDO-UNICO-123", "Billing:WebhookSecret")]
    public void Stripe_host_does_not_start_and_names_the_variable_without_echoing_values(string? key, string? price, string? secret, string variable)
    {
        var ex = StripeStartupFailure(key, price, secret);

        var chain = MessageChain(ex);
        Assert.Contains(variable, chain);
        Assert.Contains("InvalidOperationException", chain);

        foreach (var value in new[] { key, price, secret }.Where(v => v is not null))
        {
            Assert.DoesNotContain(value!, chain);
            Assert.DoesNotContain(value!, ex.ToString());
        }

        Assert.DoesNotContain(Marker, chain);
        Assert.DoesNotContain(Marker, ex.ToString());
    }

    [Theory]
    [InlineData("sk_live_SEGREDO-UNICO-123")]
    [InlineData("rk_live_SEGREDO-UNICO-123")]
    public void Live_secret_key_is_refused_in_development_without_echoing_it(string liveKey)
    {
        var ex = StripeStartupFailure(liveKey, GoodPrice, GoodSecret);

        var chain = MessageChain(ex);
        Assert.Contains("STRIPE_SECRET_KEY", chain);
        Assert.Contains("live", chain);
        Assert.DoesNotContain(liveKey, chain);
        Assert.DoesNotContain(liveKey, ex.ToString());
        Assert.DoesNotContain(Marker, chain);
    }

    [Fact]
    public void Stripe_with_test_keys_starts_and_resolves_the_stripe_gateway()
    {
        using var factory = new StripeConfigTestFactory("Development", "Stripe", "sk_test_cfg-positivo-1", "price_cfg_positivo_1", "whsec_cfg_positivo_1");
        using var client = factory.CreateClient();

        Assert.IsType<StripeBillingGateway>(factory.Services.GetRequiredService<IBillingGateway>());
        Assert.Equal("price_cfg_positivo_1", factory.Services.GetRequiredService<StripeGatewayOptions>().PriceId);
    }

    [Fact]
    public void Fake_in_development_starts_and_accepts_a_secret_without_whsec_prefix()
    {
        using var factory = new StripeConfigTestFactory("Development", "Fake", null, null, "segredo-sem-prefixo");
        using var client = factory.CreateClient();

        Assert.IsType<FakeBillingGateway>(factory.Services.GetRequiredService<IBillingGateway>());
    }

    [Fact]
    public void None_starts_without_any_billing_secret_and_resolves_the_null_gateway()
    {
        using var factory = new StripeConfigTestFactory("Development", "None", null, null, null);
        using var client = factory.CreateClient();

        Assert.IsType<NullBillingGateway>(factory.Services.GetRequiredService<IBillingGateway>());
    }
}
