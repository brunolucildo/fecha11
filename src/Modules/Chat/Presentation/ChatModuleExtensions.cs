using Fecha11.Modules.Chat.Application;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Chat.Presentation;

public static class ChatModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Chat no host.</summary>
    public static IServiceCollection AddChatModule(this IServiceCollection services)
    {
        services.AddScoped<ChatUseCases>();

        return services;
    }
}
