using EventFlow.Application.Authorization;
using EventFlow.Application.Common;

namespace EventFlow.Api.Auth;

/// <summary>The user of the current HTTP request: the "sub" claim of a validated access token, or null.</summary>
internal sealed class HttpCurrentUserAccessor(IHttpContextAccessor httpContextAccessor) : ICurrentUserAccessor
{
    public Guid? UserId
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            return user?.Identity?.IsAuthenticated == true &&
                   Guid.TryParse(user.FindFirst(AuthClaims.Subject)?.Value, out var id)
                ? id
                : null;
        }
    }

    public bool HasPermission(string permission)
    {
        var user = httpContextAccessor.HttpContext?.User;
        return user?.Identity?.IsAuthenticated == true && user.HasClaim(AuthClaims.Permission, permission);
    }

    public bool IsInRole(string role)
    {
        var user = httpContextAccessor.HttpContext?.User;
        return user?.Identity?.IsAuthenticated == true && user.HasClaim(AuthClaims.Role, role);
    }
}
