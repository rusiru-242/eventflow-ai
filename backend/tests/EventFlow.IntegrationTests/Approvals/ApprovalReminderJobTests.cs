using EventFlow.Infrastructure.Jobs;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 test 10: one approval.reminder per request per interval, and two API instances never duplicate it.</summary>
public class ApprovalReminderJobTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Overdue_requests_get_one_reminder_per_interval_even_with_two_instances()
    {
        await using var second = fixture.CreateFactory();
        _ = second.CreateClient();

        var overdue = await kit.SubmittedAsync((await kit.PreparedEventAsync(withEquipment: false)).EventId);
        var fresh = await kit.SubmittedAsync((await kit.PreparedEventAsync(withEquipment: false)).EventId);
        await fixture.Database.ExecuteAsync($"UPDATE approval_requests SET requested_at = now() - interval '25 hours' WHERE id = '{overdue}'");

        await Task.WhenAll(RunAsync(fixture.Factory), RunAsync(second), RunAsync(fixture.Factory), RunAsync(second));
        (await RemindersAsync(overdue)).Should().Be(1, "two instances running at once send one reminder");
        (await RemindersAsync(fresh)).Should().Be(0, "not pending long enough");

        await RunAsync(fixture.Factory);
        (await RemindersAsync(overdue)).Should().Be(1, "the interval has not passed again");

        // A day later: the next reminder, numbered 2.
        await fixture.Database.ExecuteAsync(
            $"UPDATE outbox_messages SET occurred_at = now() - interval '25 hours' WHERE type = 'approval.reminder' AND payload->>'approvalRequestId' = '{overdue}'");
        await Task.WhenAll(RunAsync(fixture.Factory), RunAsync(second));
        (await RemindersAsync(overdue)).Should().Be(2);
        (await kit.CountAsync(
                $"SELECT count(*) FROM outbox_messages WHERE type = 'approval.reminder' AND payload->>'approvalRequestId' = '{overdue}' AND (payload->>'reminderNumber')::int = 2"))
            .Should().Be(1);

        // Decided requests are no longer reminded.
        (await kit.DecideAsync(overdue, "Approve", await kit.ApproverAsync())).EnsureSuccessStatusCode();
        await fixture.Database.ExecuteAsync(
            $"UPDATE outbox_messages SET occurred_at = now() - interval '25 hours' WHERE type = 'approval.reminder' AND payload->>'approvalRequestId' = '{overdue}'");
        await RunAsync(fixture.Factory);
        (await RemindersAsync(overdue)).Should().Be(2);
    }

    private static async Task<JobRunSummary> RunAsync(WebApplicationFactory<Program> factory)
    {
        var services = factory.Services;
        var job = services.GetRequiredService<ApprovalReminderJob>();
        var options = services.GetRequiredService<IOptionsMonitor<JobOptions>>().Get(ApprovalReminderJob.JobName);
        var run = new JobOptions { BatchSize = options.BatchSize, MaxBatchesPerRun = 10, Interval = options.Interval };
        return await services.GetRequiredService<JobRunner>().RunOnceAsync(job, run, CancellationToken.None);
    }

    private Task<long> RemindersAsync(Guid request) =>
        kit.CountAsync($"SELECT count(*) FROM outbox_messages WHERE type = 'approval.reminder' AND payload->>'approvalRequestId' = '{request}'");
}
