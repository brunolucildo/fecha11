using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Administration.Presentation;

public static class AdministrationModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Administration no host.</summary>
    public static IServiceCollection AddAdministrationModule(this IServiceCollection services) => services;
}
