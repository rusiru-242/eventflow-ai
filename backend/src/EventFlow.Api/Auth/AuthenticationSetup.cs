using System.Security.Claims;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace EventFlow.Api.Auth;

internal static class AuthenticationSetup
{
    /// <summary>
    /// JWT bearer authentication and permission-based authorization. Every endpoint requires an authenticated user
    /// unless it is explicitly marked AllowAnonymous (fallback policy). Fails fast when the JWT settings are missing.
    /// </summary>
    public static IServiceCollection AddConfiguredAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        var problems = jwt.Validate();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Authentication is not configured: " + string.Join(" ", problems) +
                " For local development run scripts/dev/set-dev-secrets.ps1 (see docs/SECURITY.md); elsewhere set the " +
                "environment variables Jwt__Issuer, Jwt__Audience and Jwt__SigningKey.");
        }

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false; // keep "sub", "role" and "perm" as issued
                options.TokenValidationParameters = AccessTokenService.ValidationParameters(jwt);
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal;
                        var validator = context.HttpContext.RequestServices.GetRequiredService<SecurityStampValidator>();
                        if (!Guid.TryParse(principal?.FindFirstValue(AuthClaims.Subject), out var userId) ||
                            !await validator.IsCurrentAsync(userId, principal?.FindFirstValue(AuthClaims.SecurityStampHash),
                                context.HttpContext.RequestAborted))
                        {
                            context.Fail("The access token is no longer valid.");
                        }
                    },
                };
            });

        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build());

        return services;
    }
}
