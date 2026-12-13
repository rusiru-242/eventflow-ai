namespace EventFlow.Api.Configuration;

internal static class CorsConfiguration
{
    public const string PolicyName = "Default";

    /// <summary>
    /// Reads allowed origins from <c>Cors:AllowedOrigins</c>: a JSON array (appsettings, or indexed environment
    /// variables <c>Cors__AllowedOrigins__0</c>, <c>__1</c>, …) or a comma/semicolon separated string
    /// (<c>Cors__AllowedOrigins</c>). Array entries win: when an appsettings file lists origins (Development does),
    /// a comma-separated variable is ignored, so override them with indexed variables. appsettings.json has an
    /// empty array, so Docker and Production can use the comma form. No origins means no cross-origin access.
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
                    .WithExposedHeaders("ETag", "Location", "Idempotent-Replayed", "Content-Disposition", "Retry-After");
            }
        }));

        return services;
    }
}
