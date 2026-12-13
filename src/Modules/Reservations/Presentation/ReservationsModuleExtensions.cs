using Fecha11.Modules.Reservations.Application;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fecha11.Modules.Reservations.Presentation;

public static class ReservationsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Reservations no host.</summary>
    public static IServiceCollection AddReservationsModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<IOrganizerReservationInitializer, OrganizerReservationInitializer>();
        services.AddScoped<IReservationStatusLookup, ReservationStatusLookup>();
        services.AddScoped<IOccurrencePendingCountLookup, OccurrencePendingCountLookup>();
        services.AddScoped<IOccurrenceRecipientsLookup, OccurrenceRecipientsLookup>();
        services.AddScoped<IReservationParticipantLookup, ReservationParticipantLookup>();
        services.AddScoped<RequestReservationUseCase>();
        services.AddScoped<InviteGroupToMatchUseCase>();
        services.AddScoped<JoinWaitlistUseCase>();
        services.AddScoped<ReviewReservationUseCase>();
        services.AddScoped<ListReservationsUseCase>();
        services.AddScoped<SetPaymentStatusUseCase>();
        services.AddScoped<GetPaymentSummaryUseCase>();
        services.AddScoped<ListMyReservationsUseCase>();
        services.AddScoped<PlayerStatisticsUseCase>();
        services.AddScoped<IPlayerStatisticsReader, PlayerStatisticsReader>();

        return services;
    }
}
