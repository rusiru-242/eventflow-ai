using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace EventFlow.Infrastructure.Tickets;

/// <summary>
/// Signed ticket QR payloads: <c>1.&lt;ticketId&gt;.&lt;eventId&gt;.&lt;mac&gt;</c>, each part base64url, where
/// <c>mac = HMAC-SHA256(key, "1|ticketId|eventId|code")</c>. The ticket code is part of the signed message but never
/// appears in the payload, so a payload cannot be forged without both the key and the code, and re-issuing the
/// code would invalidate every earlier QR. Whether a ticket is still valid is checked in the database at scan time.
/// </summary>
public sealed class QrTicketSigner(IOptions<QrOptions> options)
{
    public const string Version = "1";

    private const int MacBytes = 32;
    private const int MaxPayloadLength = 128;

    private readonly byte[] key = Encoding.UTF8.GetBytes(options.Value.SigningKey);

    public string Sign(Guid ticketId, Guid eventId, string code) =>
        string.Join('.', Version, Base64Url.EncodeToString(ticketId.ToByteArray()), Base64Url.EncodeToString(eventId.ToByteArray()),
            Base64Url.EncodeToString(Mac(ticketId, eventId, code)));

    /// <summary>Splits a payload without trusting it. Returns false for anything that is not a well-formed v1 payload.</summary>
    public static bool TryParse(string? payload, out QrPayload parsed)
    {
        parsed = default;
        if (string.IsNullOrEmpty(payload) || payload.Length > MaxPayloadLength)
        {
            return false;
        }

        var parts = payload.Split('.');
        if (parts.Length != 4 || parts[0] != Version
            || !TryGuid(parts[1], out var ticketId) || !TryGuid(parts[2], out var eventId)
            || !TryBytes(parts[3], MacBytes, out var mac))
        {
            return false;
        }

        parsed = new QrPayload(ticketId, eventId, mac);
        return true;
    }

    /// <summary>Recomputes the MAC with the stored code and compares in constant time.</summary>
    public bool Verify(QrPayload payload, string code) =>
        CryptographicOperations.FixedTimeEquals(Mac(payload.TicketId, payload.EventId, code), payload.Mac);

    private byte[] Mac(Guid ticketId, Guid eventId, string code) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{Version}|{ticketId:D}|{eventId:D}|{code}"));

    private static bool TryGuid(string part, out Guid value)
    {
        value = Guid.Empty;
        if (!TryBytes(part, 16, out var bytes))
        {
            return false;
        }

        value = new Guid(bytes);
        return true;
    }

    private static bool TryBytes(string part, int length, out byte[] bytes)
    {
        bytes = [];
        if (!Base64Url.IsValid(part, out var decodedLength) || decodedLength != length)
        {
            return false;
        }

        bytes = Base64Url.DecodeFromChars(part);
        return true;
    }
}

public readonly record struct QrPayload(Guid TicketId, Guid EventId, byte[] Mac);
