namespace EventFlow.Domain.Ai;

public enum AiWorkflowStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    TimedOut,
    Cancelled,
}
