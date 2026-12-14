namespace EventFlow.Domain.Ai;

/// <summary>
/// The run lifecycle: Queued → Running → AwaitingReview, or Failed / Cancelled from Queued and Running; a Failed run can
/// be queued again. Succeeded and TimedOut are part of the schema and are not reached yet (a stalled run is Failed).
/// </summary>
public static class AiRunStateMachine
{
    private static readonly HashSet<(AiWorkflowStatus From, AiWorkflowStatus To)> Moves =
    [
        (AiWorkflowStatus.Queued, AiWorkflowStatus.Running),
        (AiWorkflowStatus.Queued, AiWorkflowStatus.Failed),
        (AiWorkflowStatus.Queued, AiWorkflowStatus.Cancelled),
        (AiWorkflowStatus.Running, AiWorkflowStatus.AwaitingReview),
        (AiWorkflowStatus.Running, AiWorkflowStatus.Failed),
        (AiWorkflowStatus.Running, AiWorkflowStatus.Cancelled),
        (AiWorkflowStatus.Failed, AiWorkflowStatus.Queued),
    ];

    public static bool CanMove(AiWorkflowStatus from, AiWorkflowStatus to) => Moves.Contains((from, to));
}
