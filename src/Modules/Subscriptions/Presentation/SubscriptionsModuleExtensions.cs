using Fecha11.Modules.Subscriptions.Application;
using Fecha11.Shared.Contracts.Subscriptions;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Subscriptions.Presentation;

public static class SubscriptionsModuleExtensions
{
    /// <summary>
    /// Registra os casos de uso e o contrato público do módulo Subscriptions no host. <c>BillingOptions</c> e o
    /// <c>IBillingGateway</c> (None/Fake) são registrados pelo host, que valida a configuração na inicialização.
    /// </summary>
    public static IServiceCollection AddSubscriptionsModule(this IServiceCollection services)
    {
        services.AddScoped<SubscriptionUseCases>();
        services.AddScoped<ReconcileSubscriptionsJob>();
        services.AddScoped<IOrganizerSubscriptionLookup, OrganizerSubscriptionLookup>();
        return services;
    }
}
