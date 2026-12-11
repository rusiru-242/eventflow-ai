using System.Collections.Concurrent;
using EventFlow.Application.Authorization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace EventFlow.Api.Auth;

/// <summary>
/// Turns a permission code used as a policy name (<c>.RequireAuthorization("events.create")</c>) into a policy that
/// requires an authenticated user with a matching "perm" claim. Other policy names fall back to the default provider.
/// </summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    private readonly ConcurrentDictionary<string, AuthorizationPolicy> _policies = new(StringComparer.Ordinal);

    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (Permissions.IsKnown(policyName))
        {
            return Task.FromResult<AuthorizationPolicy?>(_policies.GetOrAdd(policyName, static code =>
                new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                    .RequireAuthenticatedUser()
                    .RequireClaim(AuthClaims.Permission, code)
                    .Build()));
        }

        return base.GetPolicyAsync(policyName);
    }
}
