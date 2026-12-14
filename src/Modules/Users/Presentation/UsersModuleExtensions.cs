using Fecha11.Modules.Users.Application;
using Fecha11.Shared.Contracts.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fecha11.Modules.Users.Presentation;

public static class UsersModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Users no host.</summary>
    public static IServiceCollection AddUsersModule(this IServiceCollection services)
    {
        services.AddScoped<IUserProfileInitializer, UserProfileInitializer>();
        services.AddScoped<IUserDisplayNameLookup, UserDisplayNameLookup>();
        services.AddScoped<IUserIdsByFullNameLookup, UserFullNameLookup>();
        services.AddScoped<IUserBirthDateLookup, UserBirthDateLookup>();
        services.AddScoped<IUserPhotoLookup, UserPhotoLookup>();

        // Foto de perfil (spec 0034). O host sobrescreve a base pública (a mesma da capa).
        services.TryAddSingleton(new UserPhotoUrlOptions(null));
        services.TryAddSingleton<UserPhotoUrlBuilder>();
        services.AddScoped<UploadProfilePhotoUseCase>();
        services.AddScoped<RemoveProfilePhotoUseCase>();

        // Casos de uso da spec 0005 (fatia 1 — "Perfil").
        services.AddScoped<GetUserProfileUseCase>();
        services.AddScoped<UpdateUserProfileUseCase>();

        // Casos de uso da spec 0005 (fatia 2 — "Preferências esportivas").
        services.AddScoped<GetUserPreferencesUseCase>();
        services.AddScoped<UpdateUserPreferencesUseCase>();

        return services;
    }
}
