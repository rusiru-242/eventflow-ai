namespace EventFlow.Application.Authorization;

/// <summary>Claim types in EventFlow access tokens. Kept short so the token stays small.</summary>
public static class AuthClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string Permission = "perm";

    /// <summary>A truncated SHA-256 hash of the user's security stamp (never the stamp itself).</summary>
    public const string SecurityStampHash = "sst";

    public const string TokenId = "jti";

    /// <summary>The refresh-token family (login session) the access token was issued for.</summary>
    public const string SessionId = "sid";
}
