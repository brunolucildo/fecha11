using System.Net.Http.Headers;
using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Modules.Subscriptions.Infrastructure;

namespace Fecha11.Api.Infrastructure;

/// <summary>Registro do adaptador Stripe de cobrança (spec 0039).</summary>
public static class StripeBillingRegistration
{
    /// <summary>
    /// Registra <see cref="StripeGatewayOptions"/> e o <see cref="StripeBillingGateway"/> como <see cref="IBillingGateway"/>.
    /// A chave secreta só entra no cabeçalho do <see cref="HttpClient"/>. O timeout do cliente é maior que o de 10 s
    /// do gateway (que controla o seu por token) e os loggers padrão do <c>IHttpClientFactory</c> são removidos:
    /// registrariam a URI com o id da assinatura (<c>sub_…</c>).
    /// </summary>
    public static IHttpClientBuilder AddStripeBilling(
        this IServiceCollection services,
        BillingOptions billingOptions,
        string secretKey,
        string frontendBaseUrl)
    {
        services.AddSingleton(new StripeGatewayOptions
        {
            PriceId = billingOptions.StripePriceId,
            WebhookSecret = billingOptions.WebhookSecret,
            FrontendBaseUrl = frontendBaseUrl.Trim().TrimEnd('/'),
        });

        return services
            .AddHttpClient<IBillingGateway, StripeBillingGateway>(client =>
            {
                client.BaseAddress = new Uri("https://api.stripe.com/");
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secretKey);
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .RemoveAllLoggers();
    }
}
