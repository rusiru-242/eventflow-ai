using EventFlow.Infrastructure.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Ai;

public static class AiDependencyInjection
{
    /// <summary>
    /// The backend side of the AI service (docs/adr/0005-ai-service-authentication.md). The dispatcher job is registered
    /// with the other recurring jobs. A set but invalid configuration stops the API at start-up.
    /// </summary>
    public static IServiceCollection AddAiServices(this IServiceCollection services, IConfiguration configuration)
    {
        var jwtKey = configuration[$"{JwtOptions.SectionName}:SigningKey"];
        services.AddOptions<AiServiceOptions>().Bind(configuration.GetSection(AiServiceOptions.SectionName))
            .Validate(o => o.Validate(jwtKey) is null,
                "AiService is invalid: the shared secret needs at least 32 bytes and must differ from Jwt:SigningKey, " +
                "and BaseUrl must be an http(s) URL.")
            .ValidateOnStart();
        services.AddSingleton<ServiceTokens>();
        services.AddHttpClient<AiServiceClient>((sp, client) =>
            client.Timeout = sp.GetRequiredService<IOptions<AiServiceOptions>>().Value.RequestTimeout);
        services.AddScoped<AiRunQueue>();
        services.AddScoped<VenueCandidateService>();
        services.AddScoped<VenueShortlistService>();
        services.AddScoped<ResourceCandidateService>();
        services.AddScoped<ResourcePlanService>();
        services.AddScoped<BudgetAdviceService>();
        services.AddScoped<AiWorkflowService>();
        services.AddScoped<ApprovalAssistanceService>();
        services.AddScoped<AiRunService>();
        services.AddScoped<AiCallbackService>();
        services.AddScoped<ProposalReviewService>();
        services.AddScoped<AiContextService>();
        return services;
    }
}
