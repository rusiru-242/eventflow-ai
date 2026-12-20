namespace EventFlow.Infrastructure.Email;

/// <summary>
/// Configuration section <c>Email</c> (environment variables <c>Email__Resend__ApiKey</c> and so on; the API host also accepts
/// the short names <c>RESEND_API_KEY</c>, <c>EMAIL_FROM_ADDRESS</c> and <c>EMAIL_FROM_NAME</c>). Delivery is "configured" only
/// when both the API key and a sender address are present; until then the system runs with e-mail DISABLED.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>Secret. Never logged, never returned by any endpoint.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>An address on a domain verified at the provider (SPF, DKIM), for example <c>no-reply@example.org</c>.</summary>
    public string FromAddress { get; set; } = "";

    public string FromName { get; set; } = "EventFlow AI";

    public string BaseUrl { get; set; } = "https://api.resend.com";

    /// <summary>Per HTTP attempt.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Attempts per send (the first try plus retries on timeouts, 429 and 5xx).</summary>
    public int MaxAttempts { get; set; } = 3;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromSeconds(15);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(FromAddress);

    /// <summary>Null when valid. An invalid <em>partial</em> configuration is reported, so a typo does not silently disable e-mail.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(ApiKey) != string.IsNullOrWhiteSpace(FromAddress))
        {
            return "Email: set both the API key (RESEND_API_KEY) and the sender address (EMAIL_FROM_ADDRESS), or neither.";
        }

        if (!IsConfigured)
        {
            return null;
        }

        if (!FromAddress.Contains('@', StringComparison.Ordinal) || FromAddress.Any(char.IsWhiteSpace) || FromAddress.Contains('<', StringComparison.Ordinal))
        {
            return "Email:FromAddress must be a plain address such as no-reply@example.org.";
        }

        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps && !url.IsLoopback)
        {
            return "Email:BaseUrl must be an https URL.";
        }

        return MaxAttempts is < 1 or > 10 || Timeout < TimeSpan.FromSeconds(1) || Timeout > TimeSpan.FromMinutes(1)
            ? "Email: MaxAttempts must be 1-10 and Timeout 1 s - 60 s."
            : null;
    }
}
