using System.Buffers.Text;
using System.Security.Cryptography;

namespace EventFlow.Infrastructure.Attendance;

/// <summary>Ticket codes: 16 random bytes (128 bits) as 22 URL-safe base64 characters, unguessable and unique.</summary>
internal static class TicketCodes
{
    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}
