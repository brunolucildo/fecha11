using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Discovery.Presentation;

public static class DiscoveryModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Discovery no host.</summary>
    public static IServiceCollection AddDiscoveryModule(this IServiceCollection services) => services;
}
