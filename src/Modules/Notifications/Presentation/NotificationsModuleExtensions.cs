using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Notifications.Presentation;

public static class NotificationsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Notifications no host.</summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services) => services;
}
