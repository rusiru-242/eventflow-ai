using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_tool_calls</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiToolCall : Entity, IAppendOnly
{
    public Guid WorkflowId { get; set; }
    public required string Agent { get; set; }
    public required string ToolName { get; set; }
    public string Arguments { get; set; } = "{}";
    public int? StatusCode { get; set; }
    public int? ResultBytes { get; set; }
    public int? DurationMs { get; set; }
    public DateTime CalledAt { get; set; }
}
