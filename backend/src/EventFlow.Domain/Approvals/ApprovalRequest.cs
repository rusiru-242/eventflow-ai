using EventFlow.Domain.Common;

namespace EventFlow.Domain.Approvals;

/// <summary>Table <c>approval_requests</c> (see docs/DATABASE_DESIGN.md).</summary>
public class ApprovalRequest : AggregateEntity
{
    public Guid EventId { get; set; }
    public Guid? ProposalId { get; set; }
    public Guid? PolicyId { get; set; }
    public Guid RequiredRoleId { get; set; }
    public int MinApprovals { get; set; }
    public ApprovalRequestStatus Status { get; set; } = ApprovalRequestStatus.Pending;
    public Guid RequestedBy { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}
