using EventFlow.Domain.Ai;
using FluentAssertions;

namespace EventFlow.UnitTests;

public class AiRunStateMachineTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Exactly_the_documented_moves_are_allowed()
    {
        var allowed = from a in Enum.GetValues<AiWorkflowStatus>()
                      from b in Enum.GetValues<AiWorkflowStatus>()
                      where AiRunStateMachine.CanMove(a, b)
                      select $"{a}>{b}";

        allowed.Should().BeEquivalentTo(
            "Queued>Running", "Queued>Failed", "Queued>Cancelled",
            "Running>AwaitingReview", "Running>Failed", "Running>Cancelled", "Failed>Queued");
    }

    [Fact]
    public void A_run_that_never_started_still_gets_a_start_time_when_it_finishes()
    {
        var run = new AiWorkflow();
        run.Cancel(Now);

        run.StartedAt.Should().Be(Now);
        run.FinishedAt.Should().Be(Now);
    }

    [Fact]
    public void Progress_starts_the_run_and_never_goes_backwards()
    {
        var run = new AiWorkflow();
        run.ReportProgress("plan", 60, Now);
        run.ReportProgress("collect_context", 20, Now);

        run.Status.Should().Be(AiWorkflowStatus.Running);
        run.ProgressPercent.Should().Be(60);
    }

    [Fact]
    public void A_finished_run_rejects_further_moves_and_a_failed_one_can_be_queued_again()
    {
        var run = new AiWorkflow();
        run.Fail("first line\nsecond line", Now);
        run.Error.Should().Be("first line second line");
        FluentActions.Invoking(() => run.AwaitReview(Now)).Should().Throw<InvalidOperationException>();

        var dispatch = Guid.NewGuid();
        run.Retry(dispatch);

        run.Status.Should().Be(AiWorkflowStatus.Queued);
        run.DispatchId.Should().Be(dispatch);
        run.Error.Should().BeNull();
        run.StartedAt.Should().BeNull();
    }
}
