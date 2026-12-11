using System.Text;

namespace EventFlow.Infrastructure.Auth;

/// <summary>
/// Configuration section <c>Jwt</c>. The signing key is a secret: it comes from user-secrets
/// (scripts/dev/set-dev-secrets.ps1) or the environment variable <c>Jwt__SigningKey</c>, never from a tracked file.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const int MinimumSigningKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 14;

    /// <summary>
    /// How long a user's security stamp is cached when validating access tokens: the maximum time an access token
    /// keeps working after a role change, password change, lockout or logout-all on another API instance.
    /// </summary>
    public int SecurityStampCacheSeconds { get; set; } = 60;

    public byte[] SigningKeyBytes() => Encoding.UTF8.GetBytes(SigningKey);

    /// <summary>Returns the configuration problems (empty when valid). Never includes the key itself.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Issuer))
        {
            problems.Add("Jwt:Issuer is missing.");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            problems.Add("Jwt:Audience is missing.");
        }

        if (string.IsNullOrWhiteSpace(SigningKey))
        {
            problems.Add("Jwt:SigningKey is missing.");
        }
        else if (SigningKeyBytes().Length < MinimumSigningKeyBytes)
        {
            problems.Add($"Jwt:SigningKey is too short (at least {MinimumSigningKeyBytes} bytes are required).");
        }

        if (AccessTokenMinutes is < 1 or > 60)
        {
            problems.Add("Jwt:AccessTokenMinutes must be between 1 and 60.");
        }

        if (RefreshTokenDays is < 1 or > 90)
        {
            problems.Add("Jwt:RefreshTokenDays must be between 1 and 90.");
        }

        if (SecurityStampCacheSeconds is < 0 or > 60)
        {
            problems.Add("Jwt:SecurityStampCacheSeconds must be between 0 and 60.");
        }

        return problems;
    }
}

/// <summary>Configuration section <c>App</c>: public URLs used in account e-mails.</summary>
public sealed class AppLinkOptions
{
    public const string SectionName = "App";

    /// <summary>Base URL of the web app, e.g. https://app.example.com. Links point to its pages.</summary>
    public string PublicWebUrl { get; set; } = "http://localhost:5173";
}
