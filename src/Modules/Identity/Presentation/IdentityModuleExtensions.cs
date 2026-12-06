using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Identity.Presentation;

public static class IdentityModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Identity no host.</summary>
    public static IServiceCollection AddIdentityModule(this IServiceCollection services) => services;
}
