namespace EventFlow.Domain.Ai;

public enum AiWorkflowStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Cancelled,

    /// <summary>A proposal was submitted and waits for a human.</summary>
    AwaitingReview,
}
