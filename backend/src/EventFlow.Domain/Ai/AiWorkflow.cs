using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_workflows</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiWorkflow : AggregateEntity
{
    public Guid EventId { get; set; }
    public Guid EventRequestId { get; set; }
    public AiWorkflowStatus Status { get; set; } = AiWorkflowStatus.Queued;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }
    public Guid? TriggeredBy { get; set; }
    public string? Model { get; set; }
    public int TokensUsed { get; set; }
}
