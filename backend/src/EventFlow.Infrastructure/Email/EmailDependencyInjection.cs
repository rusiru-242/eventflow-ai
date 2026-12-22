using EventFlow.Application.Common;
using EventFlow.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Email;

public static class EmailDependencyInjection
{
    /// <summary>
    /// E-mail delivery. Development logs e-mails. Elsewhere the Resend sender is used when <c>RESEND_API_KEY</c> and
    /// <c>EMAIL_FROM_ADDRESS</c> are both set; otherwise the system starts with e-mail DISABLED (one warning at start, a readiness
    /// detail, a line in the admin system health): registration and password reset answer 503, notification e-mails retry in the outbox
    /// and are dead-lettered where the admin sees them. Nothing is dropped silently. Call before <c>AddIdentityAndTokens</c> and
    /// <c>AddNotifications</c>, whose defaults only apply when nothing is registered yet.
    /// </summary>
    public static IServiceCollection AddEmailDelivery(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.SectionName))
            .PostConfigure(options =>
            {
                // The short names a host dashboard uses; the Email__* variables win when both are set.
                options.ApiKey = First(options.ApiKey, configuration["RESEND_API_KEY"]);
                options.FromAddress = First(options.FromAddress, configuration["EMAIL_FROM_ADDRESS"]);
                options.FromName = First(configuration["EMAIL_FROM_NAME"], options.FromName);
            })
            .Validate(o => o.Validate() is null, "Email settings are invalid (see EmailOptions.Validate).")
            .ValidateOnStart();

        services.AddSingleton<EmailStatus>();
        services.AddSingleton<AccountEmailQueue>();
        services.AddHttpClient<ResendClient>((sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<EmailOptions>>().Value;
            http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
            http.Timeout = Timeout.InfiniteTimeSpan; // each attempt has its own timeout (EmailOptions.Timeout)
        });
        services.AddHostedService<AccountEmailWorker>();
        services.AddHostedService<EmailStartupNotice>();

        services.AddSingleton<IEmailSender>(sp => Choose<IEmailSender>(
            sp, isDevelopment, () => new LoggingEmailSender(sp.GetRequiredService<ILogger<LoggingEmailSender>>()),
            () => new ResendEmailSender(sp.GetRequiredService<ResendClient>()), () => new NotConfiguredEmailSender()));
        services.AddSingleton<IAccountEmailSender>(sp => Choose<IAccountEmailSender>(
            sp, isDevelopment, () => new LoggingAccountEmailSender(sp.GetRequiredService<ILogger<LoggingAccountEmailSender>>()),
            () => new ResendAccountEmailSender(sp.GetRequiredService<AccountEmailQueue>(), sp.GetRequiredService<IOptions<Auth.AppLinkOptions>>()),
            () => new NotConfiguredAccountEmailSender()));
        return services;
    }

    private static T Choose<T>(IServiceProvider sp, bool isDevelopment, Func<T> logging, Func<T> resend, Func<T> notConfigured)
    {
        if (isDevelopment)
        {
            return logging();
        }

        return sp.GetRequiredService<IOptions<EmailOptions>>().Value.IsConfigured ? resend() : notConfigured();
    }

    private static string First(string? preferred, string? fallback) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred.Trim() : fallback?.Trim() ?? "";
}

/// <summary>Logs, once, how e-mail will behave in this process. Never logs the key or the sender address' domain secrets.</summary>
public sealed partial class EmailStartupNotice(IOptions<EmailOptions> options, Microsoft.Extensions.Hosting.IHostEnvironment environment, ILogger<EmailStartupNotice> logger)
    : Microsoft.Extensions.Hosting.IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(environment))
        {
            return Task.CompletedTask;
        }

        if (options.Value.IsConfigured)
        {
            LogConfigured(logger, options.Value.FromAddress);
        }
        else
        {
            LogDisabled(logger);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "E-mail delivery: Resend, sender {From}")]
    private static partial void LogConfigured(ILogger logger, string from);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "E-mail delivery is DISABLED: RESEND_API_KEY and EMAIL_FROM_ADDRESS are not set. Registration and password reset answer 503; " +
                  "notification e-mails stay in the outbox and are dead-lettered (visible to administrators). See docs/DEPLOYMENT.md.")]
    private static partial void LogDisabled(ILogger logger);
}

/// <summary>Readiness detail: Healthy either way (the API works without e-mail), but the description says DISABLED so it is not missed.</summary>
public sealed class EmailHealthCheck(IOptions<EmailOptions> options, EmailStatus status) : IHealthCheck
{
    public const string Name = "email";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>
        {
            ["email"] = options.Value.IsConfigured ? "configured" : "disabled",
            ["sent"] = status.Sent,
            ["failed"] = status.Failed,
            ["dropped"] = status.Dropped,
        };
        return Task.FromResult(options.Value.IsConfigured
            ? HealthCheckResult.Healthy("E-mail delivery is configured.", data)
            : HealthCheckResult.Healthy("E-mail delivery is DISABLED (RESEND_API_KEY / EMAIL_FROM_ADDRESS not set).", data));
    }
}
