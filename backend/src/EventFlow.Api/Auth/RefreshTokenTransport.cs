using System.Text.Json.Serialization;
using EventFlow.Infrastructure.Auth;

namespace EventFlow.Api.Auth;

/// <summary>
/// How the refresh token travels. Web (default): an HttpOnly cookie (SameSite from Auth:RefreshCookie, Strict by default) limited to /api/v1/auth,
/// Secure except in Development over plain http; never in the JSON body. Mobile (header <c>X-Client: mobile</c>):
/// in the JSON body, both ways.
/// </summary>
internal static class RefreshTokenTransport
{
    public const string CookieName = "ef_refresh";
    public const string CookiePath = "/api/v1/auth";
    public const string ClientHeader = "X-Client";
    public const string MobileClient = "mobile";

    public static bool IsMobile(HttpRequest request) =>
        string.Equals(request.Headers[ClientHeader].ToString(), MobileClient, StringComparison.OrdinalIgnoreCase);

    public static string? Read(HttpRequest request, string? bodyToken) =>
        IsMobile(request) ? bodyToken : request.Cookies[CookieName];

    /// <summary>Sets the cookie for web clients and returns the response body.</summary>
    public static TokenResponse Issue(HttpContext context, AuthSession session)
    {
        if (IsMobile(context.Request))
        {
            return new TokenResponse(session.AccessToken, session.AccessTokenExpiresAt, "Bearer",
                session.RefreshToken, session.RefreshTokenExpiresAt);
        }

        context.Response.Cookies.Append(CookieName, session.RefreshToken, CookieOptions(context, session.RefreshTokenExpiresAt));
        return new TokenResponse(session.AccessToken, session.AccessTokenExpiresAt, "Bearer");
    }

    public static void Clear(HttpContext context)
    {
        if (!IsMobile(context.Request))
        {
            context.Response.Cookies.Delete(CookieName, CookieOptions(context, null));
        }
    }

    private static CookieOptions CookieOptions(HttpContext context, DateTimeOffset? expires)
    {
        var environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var settings = context.RequestServices.GetService<Microsoft.Extensions.Options.IOptions<RefreshCookieOptions>>()?.Value ?? new RefreshCookieOptions();
        return new CookieOptions
        {
            HttpOnly = true,
            // SameSite=None is only honoured with Secure, so None forces it (Development over http included: the browser would drop it anyway).
            Secure = settings.Mode == SameSiteMode.None || !(environment.IsDevelopment() && !context.Request.IsHttps),
            SameSite = settings.Mode,
            Domain = string.IsNullOrWhiteSpace(settings.Domain) ? null : settings.Domain.Trim(),
            Path = CookiePath,
            Expires = expires,
            IsEssential = true,
        };
    }
}

/// <summary>Login and refresh response. RefreshToken fields are only set for mobile clients.</summary>
public sealed record TokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string TokenType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? RefreshTokenExpiresAt = null);
