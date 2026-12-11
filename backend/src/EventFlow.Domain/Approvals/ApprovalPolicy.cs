using EventFlow.Domain.Common;

namespace EventFlow.Domain.Approvals;

/// <summary>Table <c>approval_policies</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ApprovalPolicy : AggregateEntity
{
    public required string Name { get; set; }
    public ApprovalAppliesTo AppliesTo { get; set; }
    public string Condition { get; set; } = "{}";
    public Guid RequiredRoleId { get; set; }
    public int MinApprovals { get; set; } = 1;
    public int SortOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;
}
