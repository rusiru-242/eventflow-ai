namespace EventFlow.Domain.Approvals;

public enum ApprovalRequestStatus
{
    Pending,
    Approved,
    Rejected,
    ChangesRequested,
    Cancelled,
}
