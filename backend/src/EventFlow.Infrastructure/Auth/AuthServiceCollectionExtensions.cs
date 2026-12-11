using EventFlow.Application.Common;
using EventFlow.Infrastructure.Email;
using EventFlow.Infrastructure.Identity;
using EventFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EventFlow.Infrastructure.Auth;

public static class AuthServiceCollectionExtensions
{
    /// <summary>
    /// ASP.NET Core Identity (core only: no cookies) and the token services. Called by the API only; the seed command
    /// and design-time tools do not need it. The caller adds the authentication scheme (JWT bearer).
    /// </summary>
    public static IServiceCollection AddIdentityAndTokens(
        this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName));
        services.AddOptions<AppLinkOptions>().Bind(configuration.GetSection(AppLinkOptions.SectionName));
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        // Keys protect e-mail confirmation and password-reset tokens. Persisting them for several instances is a
        // hosting decision (Phase 19); a restart only invalidates links that were not used yet.
        services.AddDataProtection().SetApplicationName("EventFlow.Api");

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = true;
                options.SignIn.RequireConfirmedAccount = false;

                // At least 10 characters; the "3 of 4 classes" rule is PasswordPolicyValidator.
                options.Password.RequiredLength = PasswordPolicyValidator.MinimumLength;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 1;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<EventFlowDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddPasswordValidator<PasswordPolicyValidator>();

        services.AddSingleton<AccessTokenService>();
        services.AddSingleton<SecurityStampValidator>();
        services.AddScoped<RefreshTokenService>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<AuthService>();
        services.AddScoped<UserAdministrationService>();

        if (isDevelopment)
        {
            services.TryAddSingleton<IAccountEmailSender, LoggingAccountEmailSender>();
        }
        else
        {
            services.TryAddSingleton<IAccountEmailSender, NotConfiguredAccountEmailSender>();
        }

        return services;
    }
}
