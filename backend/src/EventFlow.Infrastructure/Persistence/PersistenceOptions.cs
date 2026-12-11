namespace EventFlow.Infrastructure.Persistence;

/// <summary>Configuration section <c>Persistence</c>. Contains no secrets.</summary>
public sealed class PersistenceOptions
{
    public const string SectionName = "Persistence";

    /// <summary>Writes audit_logs rows from the SaveChanges pipeline. The API turns it on in appsettings.json.</summary>
    public bool AuditEnabled { get; set; }

    /// <summary>Per-command timeout in seconds.</summary>
    public int CommandTimeoutSeconds { get; set; } = 30;

    /// <summary>Transient-failure retries (Neon scale-to-zero cold starts).</summary>
    public int MaxRetryCount { get; set; } = 5;

    public int MaxRetryDelaySeconds { get; set; } = 10;
}
