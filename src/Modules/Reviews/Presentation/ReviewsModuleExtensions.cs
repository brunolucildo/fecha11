using Fecha11.Modules.Reviews.Application;
using Fecha11.Shared.Contracts.Reviews;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Reviews.Presentation;

public static class ReviewsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Reviews no host.</summary>
    public static IServiceCollection AddReviewsModule(this IServiceCollection services)
    {
        services.AddScoped<IOrganizerRatingLookup, OrganizerRatingLookup>();
        services.AddScoped<ReviewUseCases>();
        services.AddScoped<ReceivedReviewsUseCase>();

        return services;
    }
}
