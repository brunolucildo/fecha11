using Fecha11.Modules.Messages.Application;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Messages.Presentation;

public static class MessagesModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Messages no host.</summary>
    public static IServiceCollection AddMessagesModule(this IServiceCollection services)
    {
        services.AddScoped<DirectMessageUseCases>();

        return services;
    }
}
