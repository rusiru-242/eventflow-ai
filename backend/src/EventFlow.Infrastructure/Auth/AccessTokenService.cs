using System.Security.Claims;
using EventFlow.Application.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventFlow.Infrastructure.Auth;

/// <summary>Who an access token is for.</summary>
public sealed record AccessTokenSubject(
    Guid UserId, string Email, string DisplayName, string? SecurityStamp,
    IReadOnlyCollection<string> Roles, IReadOnlyCollection<string> Permissions, Guid SessionId);

/// <summary>Creates HS256 access tokens (15 minutes by default).</summary>
public sealed class AccessTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public (string Token, DateTimeOffset ExpiresAt) Create(AccessTokenSubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var jwt = options.Value;
        var now = timeProvider.GetUtcNow();
        var expires = now.AddMinutes(jwt.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(AuthClaims.Subject, subject.UserId.ToString()),
            new(AuthClaims.Email, subject.Email),
            new(AuthClaims.Name, subject.DisplayName),
            new(AuthClaims.SecurityStampHash, TokenHashing.SecurityStampHash(subject.SecurityStamp)),
            new(AuthClaims.TokenId, Guid.CreateVersion7().ToString("N")),
            new(AuthClaims.SessionId, subject.SessionId.ToString()),
        };
        claims.AddRange(subject.Roles.Order(StringComparer.Ordinal).Select(r => new Claim(AuthClaims.Role, r)));
        claims.AddRange(subject.Permissions.Order(StringComparer.Ordinal).Select(p => new Claim(AuthClaims.Permission, p)));

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(CreateSigningKey(jwt), SecurityAlgorithms.HmacSha256),
        });

        return (token, expires);
    }

    public static SymmetricSecurityKey CreateSigningKey(JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SymmetricSecurityKey(options.SigningKeyBytes());
    }

    /// <summary>The validation rules the API applies to incoming access tokens.</summary>
    public static TokenValidationParameters ValidationParameters(JwtOptions options) => new()
    {
        ValidIssuer = options.Issuer,
        ValidAudience = options.Audience,
        IssuerSigningKey = CreateSigningKey(options),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RequireExpirationTime = true,
        RequireSignedTokens = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = AuthClaims.Name,
        RoleClaimType = AuthClaims.Role,
    };
}
