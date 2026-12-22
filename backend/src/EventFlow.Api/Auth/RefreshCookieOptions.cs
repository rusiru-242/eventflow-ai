namespace EventFlow.Api.Auth;

/// <summary>
/// Configuration section <c>Auth:RefreshCookie</c>: how the web refresh cookie is issued. Default: <c>SameSite=Strict</c>, host-only
/// (no Domain), <c>Secure</c> everywhere except Development over plain http. The web app and the API must then be the same SITE
/// (one origin through the web gateway, or sibling subdomains of one registrable domain). <c>None</c> is for a web app and an API on
/// different sites; it needs https, and browsers that block third-party cookies will still refuse it (docs/DEPLOYMENT.md, ADR 0013).
/// </summary>
public sealed class RefreshCookieOptions
{
    public const string SectionName = "Auth:RefreshCookie";

    public string SameSite { get; set; } = "Strict";

    /// <summary>Optional, e.g. <c>example.org</c> so <c>api.example.org</c> and <c>app.example.org</c> share the cookie. Empty means host-only.</summary>
    public string Domain { get; set; } = "";

    public SameSiteMode Mode => SameSite.ToUpperInvariant() switch
    {
        "LAX" => SameSiteMode.Lax,
        "NONE" => SameSiteMode.None,
        _ => SameSiteMode.Strict,
    };

    public string? Validate()
    {
        if (!string.Equals(SameSite, "Strict", StringComparison.OrdinalIgnoreCase) && !string.Equals(SameSite, "Lax", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(SameSite, "None", StringComparison.OrdinalIgnoreCase))
        {
            return "Auth:RefreshCookie:SameSite must be Strict, Lax or None.";
        }

        return !string.IsNullOrWhiteSpace(Domain) && (Domain.Contains("://", StringComparison.Ordinal) || Domain.Contains('/', StringComparison.Ordinal) || Domain.Contains(':', StringComparison.Ordinal))
            ? "Auth:RefreshCookie:Domain must be a bare domain name such as example.org."
            : null;
    }
}
