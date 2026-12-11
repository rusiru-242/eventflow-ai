using EventFlow.Domain.Common;

namespace EventFlow.Domain.Approvals;

/// <summary>Table <c>approval_decisions</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ApprovalDecision : Entity, IAppendOnly
{
    public Guid RequestId { get; set; }
    public Guid ApproverId { get; set; }
    public Guid RoleId { get; set; }
    public ApprovalDecisionType Decision { get; set; }
    public string? Comment { get; set; }
    public bool IsOverride { get; set; }
    public DateTime DecidedAt { get; set; }
}
