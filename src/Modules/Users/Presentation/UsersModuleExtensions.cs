using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Users.Presentation;

public static class UsersModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Users no host.</summary>
    public static IServiceCollection AddUsersModule(this IServiceCollection services) => services;
}
