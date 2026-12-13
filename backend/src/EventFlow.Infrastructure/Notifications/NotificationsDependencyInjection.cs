using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EventFlow.Infrastructure.Notifications;

public static class NotificationsDependencyInjection
{
    /// <summary>
    /// Notification delivery: options (<c>Notifications</c>), the e-mail sender (Development logs e-mails; elsewhere it
    /// fails clearly until Phase 19), the live publisher (the API replaces the no-op one with SignalR) and the service.
    /// The dispatcher and retention jobs are registered with the other recurring jobs (AddBackgroundJobs).
    /// </summary>
    public static IServiceCollection AddNotifications(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        services.AddOptions<NotificationOptions>()
            .Bind(configuration.GetSection(NotificationOptions.SectionName))
            .Validate(o => NotificationOptions.Validate(o) is null,
                $"{NotificationOptions.SectionName} is invalid (MaxAttempts 1–100, delays ≥ 1 s, OutboxRetention ≥ 7 days).")
            .ValidateOnStart();

        if (isDevelopment)
        {
            services.TryAddSingleton<IEmailSender, LoggingEmailSender>();
            services.TryAddSingleton<IPushSender, LoggingPushSender>();
        }
        else
        {
            services.TryAddSingleton<IEmailSender, NotConfiguredEmailSender>();
            services.TryAddSingleton<IPushSender, NotConfiguredPushSender>();
        }

        services.TryAddSingleton<INotificationPublisher, NullNotificationPublisher>();
        services.AddScoped<NotificationService>();
        services.AddScoped<DeviceService>();
        services.AddScoped<Platform.ContactService>();
        return services;
    }
}
