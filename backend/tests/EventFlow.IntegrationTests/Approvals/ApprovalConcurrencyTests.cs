using System.Net;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 test 8: parallel decisions close a request exactly once; a double vote is refused (each scenario 10 times).</summary>
public class ApprovalConcurrencyTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const int Rounds = 10;
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Two_approvers_on_a_single_approval_request_close_it_once_and_the_other_gets_409()
    {
        var approver = await kit.ApproverAsync();
        var approver2 = await kit.Approver2Async();
        for (var round = 0; round < Rounds; round++)
        {
            var prepared = await kit.PreparedEventAsync(withEquipment: false);
            var request = await kit.SubmittedAsync(prepared.EventId);

            var responses = await Task.WhenAll(kit.DecideAsync(request, "Approve", approver), kit.DecideAsync(request, "Approve", approver2));

            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, $"round {round}");
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            await EventKit.ShouldBeProblemAsync(loser, HttpStatusCode.Conflict, "approval-closed");
            (await kit.CountAsync($"SELECT count(*) FROM approval_decisions WHERE request_id = '{request}'")).Should().Be(1);
            (await kit.EventStatusAsync(prepared.EventId)).Should().Be("Approved");
            (await kit.CountAsync($"SELECT count(*) FROM event_status_history WHERE event_id = '{prepared.EventId}' AND to_status = 'Approved'"))
                .Should().Be(1);
        }
    }

    [Fact]
    public async Task A_quorum_of_two_reached_in_parallel_closes_once_and_a_double_vote_is_refused()
    {
        await kit.PolicyAsync(ApprovalKit.HighValue, minApprovals: 2, sortOrder: 10, name: "High-value manual event");
        var approver = await kit.ApproverAsync();
        var approver2 = await kit.Approver2Async();
        for (var round = 0; round < Rounds; round++)
        {
            // Two different approvers at once: both count, the request closes exactly once.
            var quorum = await HighValueRequestAsync();
            var both = await Task.WhenAll(kit.DecideAsync(quorum.Request, "Approve", approver), kit.DecideAsync(quorum.Request, "Approve", approver2));
            both.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK, $"round {round}");
            (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE id = '{quorum.Request}' AND status = 'Approved'")).Should().Be(1);
            (await kit.CountAsync($"SELECT count(*) FROM event_status_history WHERE event_id = '{quorum.EventId}' AND to_status = 'Approved'"))
                .Should().Be(1);
            (await kit.OutboxAsync("approval.decided", quorum.Request)).Should().Be(2);

            // The same approver twice at once: one decision, the other 409, the request stays pending.
            var doubled = await HighValueRequestAsync();
            var votes = await Task.WhenAll(kit.DecideAsync(doubled.Request, "Approve", approver), kit.DecideAsync(doubled.Request, "Approve", approver));
            votes.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, $"round {round}");
            await EventKit.ShouldBeProblemAsync(votes.Single(r => r.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "already-decided");
            (await kit.CountAsync($"SELECT count(*) FROM approval_decisions WHERE request_id = '{doubled.Request}'")).Should().Be(1);
            (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE id = '{doubled.Request}' AND status = 'Pending'")).Should().Be(1);
        }
    }

    private async Task<(Guid EventId, Guid Request)> HighValueRequestAsync()
    {
        var prepared = await kit.PreparedEventAsync(totalLimit: "2000000.00", withEquipment: false);
        await kit.ItemAsync(prepared.EventId, "Catering", 1m, "1500000.00");
        return (prepared.EventId, await kit.SubmittedAsync(prepared.EventId));
    }
}
