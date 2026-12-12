namespace EventFlow.Api.Configuration;

internal static class CorsConfiguration
{
    public const string PolicyName = "Default";

    /// <summary>
    /// Reads allowed origins from <c>Cors:AllowedOrigins</c>. Accepts either a JSON array
    /// (appsettings) or a comma/semicolon separated string (environment variable
    /// <c>Cors__AllowedOrigins</c>). No origins configured means no cross-origin access.
    /// </summary>
    public static string[] GetAllowedOrigins(IConfiguration configuration)
    {
        var section = configuration.GetSection("Cors:AllowedOrigins");

        var values = section.GetChildren().Any()
            ? section.GetChildren().Select(c => c.Value)
            : (section.Value ?? string.Empty).Split([',', ';']);

        return values
            .Select(v => v?.Trim().TrimEnd('/'))
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static IServiceCollection AddConfiguredCors(this IServiceCollection services, IConfiguration configuration)
    {
        var origins = GetAllowedOrigins(configuration);

        if (origins.Any(o => o.Contains('*', StringComparison.Ordinal)))
        {
            // Credentials (the refresh cookie) must never be allowed for any origin.
            throw new InvalidOperationException("Cors:AllowedOrigins must list exact origins; wildcards are not allowed.");
        }

        services.AddCors(options => options.AddPolicy(PolicyName, policy =>
        {
            if (origins.Length > 0)
            {
                // Credentials are needed for the HttpOnly refresh cookie; only the configured web origins get them.
                policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()
                    .WithExposedHeaders("ETag", "Location", "Idempotent-Replayed");
            }
        }));

        return services;
    }
}
