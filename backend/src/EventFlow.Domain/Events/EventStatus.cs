namespace EventFlow.Domain.Events;

public enum EventStatus
{
    Draft,
    Submitted,
    Planning,
    PlanningFailed,
    ProposalReady,
    UnderReview,
    ChangesRequested,
    Approved,
    Scheduled,
    Published,
    Completed,
    Cancelled,
    Rejected,
}
