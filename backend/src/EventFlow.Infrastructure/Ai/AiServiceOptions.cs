using System.Text;

namespace EventFlow.Infrastructure.Ai;

/// <summary>
/// Configuration section <c>AiService</c>. Without a base URL and a shared secret the AI service is "not enabled":
/// planning requests are only stored, and nothing is dispatched.
/// </summary>
public sealed class AiServiceOptions
{
    public const string SectionName = "AiService";
    public const int MinSecretBytes = 32;

    public string BaseUrl { get; set; } = "";

    /// <summary>Signs and verifies service tokens in both directions. Never the JWT or QR key.</summary>
    public string SharedSecret { get; set; } = "";

    /// <summary>Accepted (never used to sign) while the secret is being rotated.</summary>
    public string PreviousSharedSecret { get; set; } = "";

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public int MaxDispatchAttempts { get; set; } = 5;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan RetryMaxDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>A running run that reports nothing for this long is failed.</summary>
    public TimeSpan RunTimeout { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Consecutive failed calls after which dispatching pauses.</summary>
    public int CircuitFailureThreshold { get; set; } = 3;

    public TimeSpan CircuitBreakDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How far a planning proposal's budget outline may be above the request's budget limit (percent).</summary>
    public decimal BudgetTolerancePercent { get; set; } = 10m;

    /// <summary>The most venues a shortlist (and so a venue run) holds.</summary>
    public int MaxVenueCandidates { get; set; } = 10;

    /// <summary>
    /// A venue more than this many times the crowd (and at least 100 seats larger) is left out as oversized.
    /// There is no tolerance below: a venue smaller than the crowd cannot be held (ReservationService refuses it).
    /// </summary>
    public decimal MaxCapacityFactor { get; set; } = 10m;

    /// <summary>With a budget but no explicit share, a venue may cost up to this percent of it.</summary>
    public int DefaultBudgetSharePercent { get; set; } = 50;

    /// <summary>The most need lines a resource list (and so a resource run) holds.</summary>
    public int MaxResourceNeeds { get; set; } = 12;

    /// <summary>The most catalog items offered per need line, and in total across the lines.</summary>
    public int MaxResourceCandidatesPerNeed { get; set; } = 5;

    public int MaxResourceCandidates { get; set; } = 40;

    /// <summary>The most items one need line may choose.</summary>
    public int MaxResourceItemsPerLine { get; set; } = 3;

    /// <summary>The largest quantity of one item in a proposal or an allocation request from the list.</summary>
    public int MaxResourceQuantity { get; set; } = 10_000;

    /// <summary>A model's quantities for a need are clamped to the baseline plus or minus this percent.</summary>
    public int ResourceBandPercent { get; set; } = 25;

    /// <summary>The most AI runs (of any kind) one event may start in 24 hours, so one event cannot use up the shared key's daily quota.</summary>
    public int MaxRunsPerEventPerDay { get; set; } = 12;

    /// <summary>How far a "reduce quantity" budget fix lowers a line, in percent.</summary>
    public int BudgetFixReducePercent { get; set; } = 25;

    /// <summary>The most candidate fixes of a budget check.</summary>
    public int MaxBudgetFixes { get; set; } = 12;

    /// <summary>
    /// Per-attendee ratios by need word, used when a need has no quantity of its own. A need matches a rule when a word of
    /// its label (singular) equals the key. <c>quantity = max(min, ceil(attendees × perAttendee))</c>.
    /// </summary>
    public Dictionary<string, ResourceRatio> ResourceRatios { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chair"] = new(1m, 1), ["seat"] = new(1m, 1), ["table"] = new(0.1m, 1), ["microphone"] = new(0.02m, 2), ["mic"] = new(0.02m, 2),
        ["speaker"] = new(0.01m, 2), ["projector"] = new(0.01m, 1), ["screen"] = new(0.01m, 1), ["light"] = new(0.04m, 4),
        ["laptop"] = new(0.01m, 1), ["display"] = new(0.01m, 1), ["banner"] = new(0.02m, 2), ["desk"] = new(0.01m, 1),
    };

    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(SharedSecret);

    public TimeSpan Backoff(int failures)
    {
        var delay = RetryBaseDelay.TotalSeconds * Math.Pow(2, Math.Clamp(failures - 1, 0, 30));
        return TimeSpan.FromSeconds(Math.Min(delay, RetryMaxDelay.TotalSeconds));
    }

    /// <summary>The first problem, or null. Messages never contain a secret.</summary>
    public string? Validate(string? jwtSigningKey)
    {
        foreach (var (name, secret) in new[] { (nameof(SharedSecret), SharedSecret), (nameof(PreviousSharedSecret), PreviousSharedSecret) })
        {
            if (string.IsNullOrWhiteSpace(secret))
            {
                continue;
            }

            if (Encoding.UTF8.GetByteCount(secret) < MinSecretBytes)
            {
                return $"AiService:{name} must be at least {MinSecretBytes} bytes.";
            }

            if (secret == jwtSigningKey)
            {
                return $"AiService:{name} must differ from Jwt:SigningKey, or the AI service could issue user tokens.";
            }
        }

        if (!string.IsNullOrWhiteSpace(BaseUrl) &&
            (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            return "AiService:BaseUrl must be an absolute http or https URL.";
        }

        if (MaxRunsPerEventPerDay is < 1 or > 1000 || BudgetFixReducePercent is < 1 or > 90 || MaxBudgetFixes is < 1 or > 50)
        {
            return "AiService run and budget settings are out of range (MaxRunsPerEventPerDay 1-1000, BudgetFixReducePercent 1-90, MaxBudgetFixes 1-50).";
        }

        if (MaxVenueCandidates is < 1 or > 50 || MaxCapacityFactor < 1 || DefaultBudgetSharePercent is < 1 or > 100)
        {
            return "AiService venue settings are out of range (MaxVenueCandidates 1-50, MaxCapacityFactor >= 1, DefaultBudgetSharePercent 1-100).";
        }

        if (MaxResourceNeeds is < 1 or > 50 || MaxResourceCandidatesPerNeed is < 1 or > 20 || MaxResourceCandidates is < 1 or > 200 ||
            MaxResourceItemsPerLine is < 1 or > 10 || MaxResourceQuantity is < 1 or > 1_000_000 || ResourceBandPercent is < 0 or > 100 ||
            ResourceRatios.Any(r => r.Value is null || r.Value.PerAttendee <= 0 || r.Value.Min < 1))
        {
            return "AiService resource settings are out of range.";
        }

        if (BudgetTolerancePercent is < 0 or > 100)
        {
            return "AiService:BudgetTolerancePercent must be between 0 and 100.";
        }

        return MaxDispatchAttempts is < 1 or > 20 ? "AiService:MaxDispatchAttempts must be between 1 and 20."
            : CircuitFailureThreshold < 1 ? "AiService:CircuitFailureThreshold must be at least 1."
            : RequestTimeout <= TimeSpan.Zero || RetryBaseDelay <= TimeSpan.Zero || RunTimeout <= TimeSpan.Zero
                ? "AiService timeouts and delays must be positive."
                : null;
    }
}

/// <summary>A per-attendee ratio and the least quantity it gives.</summary>
public sealed class ResourceRatio
{
    public ResourceRatio()
    {
    }

    public ResourceRatio(decimal perAttendee, int min)
    {
        PerAttendee = perAttendee;
        Min = min;
    }

    public decimal PerAttendee { get; set; } = 1m;

    public int Min { get; set; } = 1;
}
