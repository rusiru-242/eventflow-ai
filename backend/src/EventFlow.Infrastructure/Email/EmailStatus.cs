namespace EventFlow.Infrastructure.Email;

/// <summary>Process-wide delivery counters, shown in the readiness detail and the admin system health. No addresses, no content.</summary>
public sealed class EmailStatus
{
    private long sent;
    private long failed;
    private long dropped;

    public long Sent => Interlocked.Read(ref sent);

    /// <summary>Sends that failed for good (provider refused, or every attempt failed).</summary>
    public long Failed => Interlocked.Read(ref failed);

    /// <summary>Account e-mails that were not even queued because the in-process queue was full.</summary>
    public long Dropped => Interlocked.Read(ref dropped);

    public void RecordSent() => Interlocked.Increment(ref sent);

    public void RecordFailed() => Interlocked.Increment(ref failed);

    public void RecordDropped() => Interlocked.Increment(ref dropped);
}
