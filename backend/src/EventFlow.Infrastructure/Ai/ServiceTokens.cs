using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// The machine identity of the AI service. It is not a user or a role: its permissions exist only in this class and
/// cannot be granted to a person, and it holds none of the human permissions.
/// </summary>
public static class AiServiceIdentity
{
    public const string Subject = "ai-service";
    public const string ScopeClaim = "scp";
    public const string ReadContext = "ai.read_context";
    public const string SubmitProposal = "ai.submit_proposal";
    public static IReadOnlyList<string> Scopes { get; } = [ReadContext, SubmitProposal];
}

/// <summary>Short-lived HS256 service tokens (docs/adr/0005-ai-service-authentication.md).</summary>
public sealed class ServiceTokens(IOptions<AiServiceOptions> options, TimeProvider timeProvider)
{
    public const string ApiIssuer = "eventflow-api";
    public const string AiAudience = "eventflow-ai-service";
    public const string AiIssuer = "eventflow-ai-service";
    public const string ApiAudience = "eventflow-api-service";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>The longest lifetime the API accepts on an incoming service token.</summary>
    public static readonly TimeSpan MaxAcceptedLifetime = TimeSpan.FromMinutes(5);

    /// <summary>The token the API presents to the AI service.</summary>
    public string CreateForAiService()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = ApiIssuer,
            Audience = AiAudience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + Lifetime,
            Subject = new ClaimsIdentity([new Claim("sub", ApiIssuer), new Claim("jti", Guid.NewGuid().ToString("N"))]),
            SigningCredentials = new SigningCredentials(Key(options.Value.SharedSecret), SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>What the API requires of a token from the AI service. Without a configured secret nothing validates.</summary>
    public static TokenValidationParameters ValidationParameters(AiServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var keys = new[] { options.SharedSecret, options.PreviousSharedSecret }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(Key).ToList<SecurityKey>();
        return new TokenValidationParameters
        {
            ValidIssuer = AiIssuer,
            ValidAudience = ApiAudience,
            IssuerSigningKeys = keys,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    }

    private static SymmetricSecurityKey Key(string secret) => new(Encoding.UTF8.GetBytes(secret));
}
