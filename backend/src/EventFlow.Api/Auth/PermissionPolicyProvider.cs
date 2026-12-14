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

        // "a|b": any one of the listed permissions (used where an own-scope and an any-scope permission both apply).
        if (policyName.Contains(PermissionPolicies.Separator, StringComparison.Ordinal))
        {
            var codes = policyName.Split(PermissionPolicies.Separator);
            if (codes.All(Permissions.IsKnown))
            {
                return Task.FromResult<AuthorizationPolicy?>(_policies.GetOrAdd(policyName, _ =>
                    new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                        .RequireAuthenticatedUser()
                        .RequireAssertion(context => codes.Any(code => context.User.HasClaim(AuthClaims.Permission, code)))
                        .Build()));
            }
        }

        // Service endpoints: the AI service's scheme only, with the named scope.
        if (policyName.StartsWith(ServiceAuthentication.PolicyPrefix, StringComparison.Ordinal))
        {
            var scope = policyName[ServiceAuthentication.PolicyPrefix.Length..];
            return Task.FromResult<AuthorizationPolicy?>(_policies.GetOrAdd(policyName, _ =>
                new AuthorizationPolicyBuilder(ServiceAuthentication.Scheme)
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => ServiceAuthentication.HasScope(context.User, scope))
                    .Build()));
        }

        return base.GetPolicyAsync(policyName);
    }
}

/// <summary>Policy names for endpoints that accept any one of several permissions.</summary>
internal static class PermissionPolicies
{
    public const char Separator = '|';

    public static string AnyOf(params string[] permissions) => string.Join(Separator, permissions);
}
