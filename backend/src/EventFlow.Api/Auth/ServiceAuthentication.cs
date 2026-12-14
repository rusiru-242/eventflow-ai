using System.Security.Claims;
using EventFlow.Infrastructure.Ai;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace EventFlow.Api.Auth;

/// <summary>
/// The AI service's own bearer scheme: another key, issuer and audience than user access tokens. Human endpoints accept
/// only the user scheme and service endpoints only this one, so neither token works on the other side.
/// </summary>
internal static class ServiceAuthentication
{
    public const string Scheme = "AiService";

    /// <summary>Policy names for service endpoints: the prefix plus one of <see cref="AiServiceIdentity.Scopes"/>.</summary>
    public const string PolicyPrefix = "service:";

    public const string ReadContext = PolicyPrefix + AiServiceIdentity.ReadContext;
    public const string SubmitProposal = PolicyPrefix + AiServiceIdentity.SubmitProposal;

    public static IServiceCollection AddAiServiceAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication().AddJwtBearer(Scheme, options => options.MapInboundClaims = false);
        services.AddOptions<JwtBearerOptions>(Scheme).Configure<IOptions<AiServiceOptions>>((jwt, ai) =>
        {
            jwt.TokenValidationParameters = ServiceTokens.ValidationParameters(ai.Value);
            jwt.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    // Only the service itself, and only with a short lifetime: a stolen token is useless soon.
                    var token = context.SecurityToken as JsonWebToken;
                    if (context.Principal?.FindFirstValue("sub") != AiServiceIdentity.Subject || token is null ||
                        token.IssuedAt == DateTime.MinValue ||
                        token.ValidTo - token.IssuedAt > ServiceTokens.MaxAcceptedLifetime)
                    {
                        context.Fail("The service token is not acceptable.");
                    }

                    return Task.CompletedTask;
                },
            };
        });
        return services;
    }

    /// <summary>The scopes come as one space-separated claim.</summary>
    public static bool HasScope(ClaimsPrincipal user, string scope) =>
        (user.FindFirstValue(AiServiceIdentity.ScopeClaim) ?? "").Split(' ').Contains(scope, StringComparer.Ordinal);
}
