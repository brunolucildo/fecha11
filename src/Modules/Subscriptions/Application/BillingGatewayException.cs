namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>Falha ao falar com o gateway de cobrança (rede, limite, erro do provedor). A mensagem é genérica: nunca carrega dados do gateway.</summary>
public sealed class BillingGatewayException : Exception
{
    public BillingGatewayException()
        : base("Falha ao comunicar com o gateway de cobrança.")
    {
    }

    public BillingGatewayException(string message)
        : base(message)
    {
    }

    public BillingGatewayException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
