using Microsoft.Extensions.DependencyInjection;

namespace Workbench;

public static class NotificationRegistration
{
    /// <summary>Registers planner, renderer, settings and the outbox sender. Desktop adds IOutlookMailSender on top.</summary>
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddSingleton<NotificationSettingsStore>(_ => new NotificationSettingsStore());
        services.AddSingleton<OutboxMailSender>(_ => new OutboxMailSender());
        services.AddSingleton<IEmailRenderer, EmailRenderer>();
        services.AddScoped<NotificationService>();
        services.AddScoped<NotificationCoordinator>();
        return services;
    }
}
