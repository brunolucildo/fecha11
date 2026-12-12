using Fecha11.Modules.Achievements.Application;
using Fecha11.Shared.Contracts.Achievements;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Achievements.Presentation;

public static class AchievementsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Achievements no host.</summary>
    public static IServiceCollection AddAchievementsModule(this IServiceCollection services)
    {
        services.AddScoped<IBadgeCatalogLookup, BadgeCatalogLookup>();
        services.AddScoped<EvaluateBadgesUseCase>();

        return services;
    }
}
