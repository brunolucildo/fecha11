using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Media.Presentation;

public static class MediaModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Media no host.</summary>
    public static IServiceCollection AddMediaModule(this IServiceCollection services) => services;
}
