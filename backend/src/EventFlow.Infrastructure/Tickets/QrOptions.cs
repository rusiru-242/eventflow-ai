using System.Text;

namespace EventFlow.Infrastructure.Tickets;

/// <summary>
/// The key that signs ticket QR payloads (HMAC-SHA256). It comes from user-secrets or the <c>Qr__SigningKey</c>
/// environment variable, never from a tracked file, and must be at least 32 bytes. The API refuses to start without it.
/// </summary>
public sealed class QrOptions
{
    public const string SectionName = "Qr";

    public const int MinimumKeyBytes = 32;

    public string SigningKey { get; set; } = "";

    public static string? Validate(QrOptions options) =>
        Encoding.UTF8.GetByteCount(options.SigningKey ?? "") >= MinimumKeyBytes
            ? null
            : $"{SectionName}:SigningKey must be at least {MinimumKeyBytes} bytes. Run scripts/dev/set-dev-secrets.ps1 or set Qr__SigningKey.";
}

/// <summary>When the door is open: from <see cref="OpensMinutesBeforeStart"/> before the start to <see cref="ClosesMinutesAfterEnd"/> after the end.</summary>
public sealed class CheckInOptions
{
    public const string SectionName = "CheckIn";

    public int OpensMinutesBeforeStart { get; set; } = 120;

    public int ClosesMinutesAfterEnd { get; set; }
}
