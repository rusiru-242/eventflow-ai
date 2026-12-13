using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Infrastructure.Admin;

public static class AdminDependencyInjection
{
    /// <summary>The staff screens' services: overview, system health, audit logs, settings and the budget list.</summary>
    public static IServiceCollection AddAdministration(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AuditOptions>().Bind(configuration.GetSection(AuditOptions.SectionName))
            .Validate(o => AuditOptions.Validate(o) is null, "Audit:MaxExportDays must be between 1 and 3660.")
            .ValidateOnStart();
        services.AddScoped<AuditLogService>();
        services.AddScoped<AdminOverviewService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<BudgetListService>();
        return services;
    }
}
