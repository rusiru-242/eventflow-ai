using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>Table <c>ai_proposals</c> (see docs/DATABASE_DESIGN.md).</summary>
public class AiProposal : AggregateEntity
{
    public Guid WorkflowId { get; set; }
    public Guid EventId { get; set; }
    public int Version { get; set; }
    public required string SchemaVersion { get; set; }
    public required string Payload { get; set; }
    public AiProposalStatus Status { get; set; } = AiProposalStatus.Draft;
    public DateTime? ExecutedAt { get; set; }
    public Guid? ExecutedBy { get; set; }
}
