namespace EventFlow.IntegrationTests.Infrastructure;

/// <summary>A wall clock that stands still until the test moves it. Timers keep running in real time.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
