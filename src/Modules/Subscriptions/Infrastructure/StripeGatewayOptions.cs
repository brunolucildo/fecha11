namespace Fecha11.Modules.Subscriptions.Infrastructure;

/// <summary>
/// Configuração do adaptador Stripe (spec 0039). A chave secreta da API <b>não</b> entra aqui: vai só para os cabeçalhos
/// do <see cref="HttpClient"/>. Classe (e não record) para que <c>ToString</c> nunca imprima o segredo do webhook.
/// </summary>
public sealed class StripeGatewayOptions
{
    /// <summary>Id do preço mensal criado no painel do Stripe (<c>price_…</c>).</summary>
    public required string PriceId { get; init; }

    /// <summary>Segredo de assinatura do endpoint do webhook (<c>whsec_…</c>). Nunca registrado em log.</summary>
    public required string WebhookSecret { get; init; }

    /// <summary>URL do front-end (https, sem barra final), base das URLs de retorno do checkout.</summary>
    public required string FrontendBaseUrl { get; init; }
}
