using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Matches.Presentation;

public static class MatchesModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Matches no host.</summary>
    public static IServiceCollection AddMatchesModule(this IServiceCollection services) => services;
}
