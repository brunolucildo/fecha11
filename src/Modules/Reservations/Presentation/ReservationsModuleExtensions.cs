using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Reservations.Presentation;

public static class ReservationsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Reservations no host.</summary>
    public static IServiceCollection AddReservationsModule(this IServiceCollection services) => services;
}
