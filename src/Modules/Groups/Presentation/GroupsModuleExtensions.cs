using Fecha11.Modules.Groups.Application;
using Fecha11.Shared.Contracts.Groups;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Groups.Presentation;

public static class GroupsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Groups no host.</summary>
    public static IServiceCollection AddGroupsModule(this IServiceCollection services)
    {
        services.AddScoped<IGroupNameLookup, GroupNameLookup>();
        services.AddScoped<IGroupMembersLookup, GroupMembersLookup>();
        services.AddScoped<IGroupPeersLookup, GroupPeersLookup>();
        services.AddScoped<GroupUseCases>();
        services.AddScoped<GroupInvitationUseCases>();

        return services;
    }
}
