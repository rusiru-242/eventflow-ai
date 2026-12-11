using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_workflow_steps</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiWorkflowStep : AggregateEntity
{
    public Guid WorkflowId { get; set; }
    public required string StepKey { get; set; }
    public required string Agent { get; set; }
    public AiStepStatus Status { get; set; } = AiStepStatus.Pending;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string Summary { get; set; } = "{}";
    public string? Error { get; set; }
}
