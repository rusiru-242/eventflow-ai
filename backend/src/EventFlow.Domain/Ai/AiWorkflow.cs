using EventFlow.Domain.Common;

namespace EventFlow.Domain.Ai;

/// <summary>
/// Table <c>ai_workflows</c> (see docs/DATABASE_DESIGN.md): one AI planning run. Status changes only through the
/// methods here, which follow <see cref="AiRunStateMachine"/>.
/// </summary>
public class AiWorkflow : AggregateEntity
{
    public const int MaxErrorLength = 500;

    public Guid EventId { get; set; }
    public Guid EventRequestId { get; set; }

    /// <summary>What the run is for (<see cref="AiWorkflowKinds"/>). An event has one active run per kind.</summary>
    public string Kind { get; set; } = AiWorkflowKinds.Planning;

    public AiWorkflowStatus Status { get; set; } = AiWorkflowStatus.Queued;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }

    /// <summary>The last error, safe to show: one line, no connection details, payloads or tokens.</summary>
    public string? Error { get; set; }

    public Guid? TriggeredBy { get; set; }
    public string? Model { get; set; }
    public int TokensUsed { get; set; }

    /// <summary>The step the AI service last reported.</summary>
    public string? ProgressStep { get; set; }

    public int ProgressPercent { get; set; }

    /// <summary>How often the current dispatch has been sent to the AI service.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Ties logs of the request, the dispatch and the callbacks together.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>
    /// The current dispatch (its outbox message id): the idempotency key sent to the AI service. A retry gets a new one, so
    /// callbacks from an earlier attempt are recognised and refused.
    /// </summary>
    public Guid? DispatchId { get; set; }

    public bool IsActive => Status is AiWorkflowStatus.Queued or AiWorkflowStatus.Running;

    public void Start(DateTime now)
    {
        if (Status == AiWorkflowStatus.Running)
        {
            return;
        }

        MoveTo(AiWorkflowStatus.Running);
        StartedAt ??= now;
    }

    public void ReportProgress(string step, int percent, DateTime now)
    {
        Start(now);
        ProgressStep = step;
        // Progress never goes backwards: callbacks may arrive out of order.
        ProgressPercent = Math.Max(ProgressPercent, Math.Clamp(percent, 0, 100));
        Error = null;
    }

    public void AwaitReview(DateTime now)
    {
        Start(now);
        MoveTo(AiWorkflowStatus.AwaitingReview);
        ProgressPercent = 100;
        Error = null;
        Finish(now);
    }

    public void Fail(string error, DateTime now)
    {
        MoveTo(AiWorkflowStatus.Failed);
        Error = OneLine(error);
        Finish(now);
    }

    public void Cancel(DateTime now)
    {
        MoveTo(AiWorkflowStatus.Cancelled);
        Finish(now);
    }

    /// <summary>A failed run goes back to the queue with a new dispatch.</summary>
    public void Retry(Guid dispatchId)
    {
        MoveTo(AiWorkflowStatus.Queued);
        DispatchId = dispatchId;
        AttemptCount = 0;
        ProgressPercent = 0;
        ProgressStep = null;
        Error = null;
        StartedAt = null;
        FinishedAt = null;
    }

    public static string OneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxErrorLength ? line : line[..MaxErrorLength];
    }

    private void Finish(DateTime now)
    {
        StartedAt ??= now; // ck_ai_workflows_finished: a finished run has a start
        FinishedAt = now < StartedAt ? StartedAt : now;
    }

    private void MoveTo(AiWorkflowStatus next)
    {
        if (!AiRunStateMachine.CanMove(Status, next))
        {
            throw new InvalidOperationException($"An AI run cannot go from {Status} to {next}.");
        }

        Status = next;
    }
}
