using System.Text;
using EventFlow.Api.Auth;
using EventFlow.Infrastructure.Ai;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Email;
using EventFlow.Infrastructure.Tickets;

namespace EventFlow.Api.Configuration;

/// <summary>
/// The Production environment refuses to start on an unsafe or incomplete configuration, and says which setting is wrong (names only:
/// no value is ever printed). Development, Docker and the test host are not checked. See docs/DEPLOYMENT.md for every setting.
/// </summary>
internal static class ProductionConfiguration
{
    public const string OpenEverythingFlag = "ForwardedHeaders:AllowNoTrustedProxies";

    /// <summary>Throws with every problem at once when the host runs as Production and the configuration is unsafe.</summary>
    public static void ThrowIfUnsafe(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        if (!environment.IsProduction())
        {
            return;
        }

        var problems = Problems(configuration);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "The API refuses to start in Production with this configuration:\n - " + string.Join("\n - ", problems) +
                "\nSee docs/DEPLOYMENT.md (environment variables). No value is shown here on purpose.");
        }
    }

    public static IReadOnlyList<string> Problems(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
        {
            problems.Add("ConnectionStrings__DefaultConnection is missing (the runtime role's connection string).");
        }

        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        problems.AddRange(jwt.Validate());
        if (!string.IsNullOrEmpty(jwt.SigningKey) && LooksLikeAPlaceholder(jwt.SigningKey))
        {
            problems.Add("Jwt:SigningKey looks like a placeholder or development value: generate a random key (openssl rand -base64 64).");
        }

        foreach (var (name, value) in new[] { ("Jwt:Issuer", jwt.Issuer), ("Jwt:Audience", jwt.Audience) })
        {
            if (LooksLikeDevelopmentName(value))
            {
                problems.Add($"{name} still has a development or Docker default; choose a name for this deployment.");
            }
        }

        var qr = configuration.GetSection(QrOptions.SectionName).Get<QrOptions>() ?? new QrOptions();
        if (Encoding.UTF8.GetByteCount(qr.SigningKey ?? "") < 32)
        {
            problems.Add("Qr:SigningKey is missing or shorter than 32 bytes.");
        }
        else if (string.Equals(qr.SigningKey, jwt.SigningKey, StringComparison.Ordinal))
        {
            problems.Add("Qr:SigningKey must differ from Jwt:SigningKey.");
        }

        var origins = CorsConfiguration.GetAllowedOrigins(configuration);
        if (origins.Length == 0)
        {
            problems.Add("Cors:AllowedOrigins is empty (set the web app's origin, e.g. https://app.example.org).");
        }

        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || IsLocal(uri.Host))
            {
                problems.Add("Cors:AllowedOrigins must hold https origins of the deployed web app only (no http, no localhost).");
                break;
            }
        }

        var webUrl = configuration["App:PublicWebUrl"];
        if (!Uri.TryCreate(webUrl, UriKind.Absolute, out var web) || web.Scheme != Uri.UriSchemeHttps || IsLocal(web.Host))
        {
            problems.Add("App:PublicWebUrl must be the https URL of the deployed web app (it is used in e-mail links).");
        }

        var ai = configuration.GetSection(AiServiceOptions.SectionName).Get<AiServiceOptions>() ?? new AiServiceOptions();
        if (!string.IsNullOrWhiteSpace(ai.BaseUrl))
        {
            if (!Uri.TryCreate(ai.BaseUrl, UriKind.Absolute, out _))
            {
                problems.Add("AiService:BaseUrl is not a valid URL.");
            }

            if (Encoding.UTF8.GetByteCount(ai.SharedSecret) < AiServiceOptions.MinSecretBytes)
            {
                problems.Add("AiService:SharedSecret is missing or shorter than 32 bytes although AiService:BaseUrl is set.");
            }
            else if (string.Equals(ai.SharedSecret, jwt.SigningKey, StringComparison.Ordinal) || string.Equals(ai.SharedSecret, qr.SigningKey, StringComparison.Ordinal))
            {
                problems.Add("AiService:SharedSecret must differ from the JWT and QR keys.");
            }
        }

        if (configuration.GetValue<bool>("Swagger:Enabled"))
        {
            problems.Add("Swagger:Enabled must be false in Production.");
        }

        if (configuration.GetValue<bool>("Seed:Demo") || !string.IsNullOrWhiteSpace(configuration["Seed:DemoUserPassword"]))
        {
            problems.Add("Seed:Demo / Seed:DemoUserPassword must not be set in Production (demo users are never created here).");
        }

        var forwarded = configuration.GetSection("ForwardedHeaders");
        if (!forwarded.GetSection("KnownProxies").GetChildren().Any() && string.IsNullOrWhiteSpace(forwarded.GetSection("KnownProxies").Value) &&
            !forwarded.GetSection("KnownNetworks").GetChildren().Any() && string.IsNullOrWhiteSpace(forwarded.GetSection("KnownNetworks").Value) &&
            !configuration.GetValue<bool>(OpenEverythingFlag))
        {
            problems.Add("ForwardedHeaders:KnownNetworks (or KnownProxies) is empty: behind the platform's proxy every client would share one rate-limit bucket " +
                         $"and appear as the proxy in the audit log. List the proxy network (docs/DEPLOYMENT.md), or set {OpenEverythingFlag}=true if the API is exposed directly.");
        }

        var cookie = configuration.GetSection(RefreshCookieOptions.SectionName).Get<RefreshCookieOptions>() ?? new RefreshCookieOptions();
        if (cookie.Validate() is { } cookieProblem)
        {
            problems.Add(cookieProblem);
        }

        var email = configuration.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();
        email.ApiKey = string.IsNullOrWhiteSpace(email.ApiKey) ? configuration["RESEND_API_KEY"] ?? "" : email.ApiKey;
        email.FromAddress = string.IsNullOrWhiteSpace(email.FromAddress) ? configuration["EMAIL_FROM_ADDRESS"] ?? "" : email.FromAddress;
        if (email.Validate() is { } emailProblem)
        {
            problems.Add(emailProblem);
        }

        return problems;
    }

    private static bool IsLocal(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
        host is "127.0.0.1" or "::1" or "0.0.0.0" or "[::1]" || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    /// <summary>Obvious non-secrets: words from examples and docs, one repeated character, or very few distinct characters.</summary>
    internal static bool LooksLikeAPlaceholder(string key)
    {
        string[] words = ["changeme", "change-me", "change_me", "placeholder", "example", "secret", "password", "development", "dev-only", "test-only", "your-key", "yourkey"];
        return words.Any(w => key.Contains(w, StringComparison.OrdinalIgnoreCase)) || key.Distinct().Count() < 12;
    }

    private static bool LooksLikeDevelopmentName(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (value.Contains("docker", StringComparison.OrdinalIgnoreCase) || value.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("development", StringComparison.OrdinalIgnoreCase) || value.EndsWith("-dev", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("test", StringComparison.OrdinalIgnoreCase));
}
