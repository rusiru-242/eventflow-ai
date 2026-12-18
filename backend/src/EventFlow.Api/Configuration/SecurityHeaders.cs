namespace EventFlow.Api.Configuration;

/// <summary>
/// Security headers on every API response (docs/SECURITY.md §10). The API serves JSON, so its Content Security
/// Policy allows nothing at all. Swagger UI (an HTML page with its own scripts and styles) gets a policy that
/// lets it run from this origin only.
/// </summary>
internal static class SecurityHeaders
{
    /// <summary>For JSON and every other API response: no resource may load, no page may frame it.</summary>
    public const string ApiCsp = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    /// <summary>
    /// For /swagger: Swagger UI's bundle, styles and images from this origin. 'unsafe-inline' is needed because
    /// Swashbuckle's index page contains an inline bootstrap script and inline styles; Swagger is served only in
    /// Development or when Swagger:Enabled is set.
    /// </summary>
    public const string SwaggerCsp =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    /// <summary>The API needs no browser capability at all.</summary>
    public const string PermissionsPolicy = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), microphone=(), payment=(), usb=()";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            // OnStarting: also applies to responses produced by later middleware (errors, 404s, rate limits).
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = PermissionsPolicy;
                if (context.Request.Headers.ContainsKey(Microsoft.Net.Http.Headers.HeaderNames.Authorization))
                {
                    // Responses to signed-in callers hold personal data: no shared or browser cache may keep them.
                    headers.CacheControl = "no-store";
                }

                headers.ContentSecurityPolicy = context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase)
                    ? SwaggerCsp
                    : ApiCsp;
                return Task.CompletedTask;
            });
            return next(context);
        });
}
