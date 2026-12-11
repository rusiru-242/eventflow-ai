using EventFlow.Application.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.Application;

public static class DependencyInjection
{
    /// <summary>Registers application-layer services.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IResourceAuthorizer, ResourceAuthorizer>();
        return services;
    }
}
