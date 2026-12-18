namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>
/// Configuração da cobrança (spec 0029, ADR 0033), montada e validada pelo host na inicialização.
/// <c>Provider</c> é <c>None</c> (padrão: sem assinatura, sem limite, sem destaque), <c>Fake</c> (só em Development)
/// ou <c>Stripe</c> (spec 0039; a chave secreta da API nunca fica aqui, só no <see cref="HttpClient"/> do host).
/// </summary>
public sealed class BillingOptions
{
    public const string None = "None";

    public const string Fake = "Fake";

    public const string Stripe = "Stripe";

    public bool IsStripe => string.Equals(Provider, Stripe, StringComparison.OrdinalIgnoreCase);

    /// <summary>Id do preço mensal no Stripe (<c>price_…</c>); não é segredo.</summary>
    public string StripePriceId { get; set; } = string.Empty;

    /// <summary>Cabeçalho que carrega a assinatura do webhook, conforme o provedor.</summary>
    public string WebhookSignatureHeader => IsStripe ? "Stripe-Signature" : "X-Billing-Signature";

    public string Provider { get; set; } = None;

    public bool Enabled => !string.Equals(Provider, None, StringComparison.OrdinalIgnoreCase);

    /// <summary>Segredo de assinatura dos webhooks (HMAC-SHA256). Nunca registrado em log.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>Texto do preço exibido na tela (o valor real vive no gateway); sem valor no código.</summary>
    public string PlanPriceLabel { get; set; } = string.Empty;

    /// <summary>Dias de carência depois do fim do período antes de perder o benefício sem notícia do gateway.</summary>
    public int GraceDays { get; set; } = 3;

    /// <summary>Partidas ativas permitidas a quem não tem direito ao benefício.</summary>
    public int FreeActiveMatchLimit { get; set; } = 3;
}
