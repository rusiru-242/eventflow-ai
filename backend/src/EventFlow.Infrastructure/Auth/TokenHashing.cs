using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace EventFlow.Infrastructure.Auth;

/// <summary>Refresh-token generation and hashing, and the security-stamp fingerprint put into access tokens.</summary>
public static class TokenHashing
{
    public const int RefreshTokenBytes = 32; // 256 bits

    /// <summary>A new opaque refresh token (base64url, 43 characters) and its SHA-256 hash.</summary>
    public static (string Token, byte[] Hash) NewRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(RefreshTokenBytes);
        try
        {
            var token = WebEncoders.Base64UrlEncode(bytes);
            return (token, HashRefreshToken(token));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>SHA-256 of the token text. Only this hash is stored (refresh_tokens.token_hash).</summary>
    public static byte[] HashRefreshToken(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }

    /// <summary>True if the text has the shape of a token this API issued (cheap pre-check before a lookup).</summary>
    public static bool LooksLikeRefreshToken(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>First 128 bits of SHA-256(security stamp), base64url. Lets the API detect an outdated token.</summary>
    public static string SecurityStampHash(string? securityStamp)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp ?? string.Empty));
        return WebEncoders.Base64UrlEncode(hash, 0, 16);
    }
}
