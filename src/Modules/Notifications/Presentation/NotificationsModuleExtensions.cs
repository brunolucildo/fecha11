using Fecha11.Modules.Notifications.Application;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fecha11.Modules.Notifications.Presentation;

public static class NotificationsModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Notifications no host.</summary>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<INotificationPublisher, NotificationPublisher>();
        services.AddScoped<NotificationContentResolver>();
        services.AddScoped<NotificationRenderer>();
        services.AddScoped<NotificationEmailRenderer>();
        services.AddScoped<NotificationPushRenderer>();
        services.AddScoped<ListNotificationsUseCase>();
        services.AddScoped<GetUnreadCountUseCase>();
        services.AddScoped<MarkNotificationReadUseCase>();
        services.AddScoped<MarkAllNotificationsReadUseCase>();

        services.AddScoped<PushSubscriptionUseCases>();
        services.AddSingleton<PushSubscriptionValidator>();

        services.AddScoped<SendMatchRemindersJob>();
        services.AddScoped<SendNotificationEmailsJob>();
        services.AddScoped<SendNotificationPushesJob>();

        return services;
    }
}
