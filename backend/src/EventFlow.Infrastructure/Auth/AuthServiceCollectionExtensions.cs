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
        // Keys protect e-mail confirmation and password-reset tokens. They live in the database (data_protection_keys, migration 10), so
        // a restart or a deploy does not invalidate links that were sent, and several instances share one key ring. They are not
        // encrypted at rest: the database is the trust boundary (docs/SECURITY.md); the tokens are also bound to the user's security stamp.
        services.AddDataProtection().SetApplicationName("EventFlow.Api").PersistKeysToDbContext<EventFlowDbContext>();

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
        services.AddScoped<AdminBootstrapService>();
        services.AddScoped<QaAccountsService>();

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
