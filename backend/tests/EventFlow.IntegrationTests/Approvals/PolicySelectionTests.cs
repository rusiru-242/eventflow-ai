using System.Net;
using EventFlow.Domain.Approvals;
using EventFlow.Domain.Budgeting;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Approvals;

/// <summary>Phase 08 test 4: routing by policy (high value with 2 approvals, standard, manual event) and no match → 409.</summary>
public class PolicySelectionTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly ApprovalKit kit = new(fixture);

    [Fact]
    public async Task Seeded_proposal_policies_route_by_the_one_million_threshold()
    {
        var policies = await fixture.Database.WithDbAsync(db => db.ApprovalPolicies.AsNoTracking().ToListAsync());
        PolicyFacts Facts(decimal total) => new(total, total, new Dictionary<BudgetCategory, decimal>(), 100, "conference", 8m);

        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.Proposal, Facts(1_000_000.01m))!.Name.Should().Be("High-value proposal");
        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.Proposal, Facts(1_000_000m))!.Name.Should().Be("Standard proposal");
        var high = policies.Single(p => p.Name == "High-value proposal");
        high.MinApprovals.Should().Be(2);
        ApprovalPolicySelector.Select(policies, ApprovalAppliesTo.ManualEvent, Facts(5_000_000m))!.Name.Should().Be("Manual event");
    }

    [Fact]
    public async Task Manual_events_route_by_value_and_no_matching_policy_is_409()
    {
        var invalid = await AuthApi.PostAsync(kit.Client, "/api/v1/approval-policies", new
        {
            name = "Broken", appliesTo = "ManualEvent", condition = new { all = new[] { new { field = "budget.secret", op = "between", value = 1 } } },
            requiredRole = "EventApprover", minApprovals = 1,
        }, await kit.AdminAsync());
        await EventKit.ShouldBeProblemAsync(invalid, HttpStatusCode.UnprocessableEntity, "invalid-condition");
        (await EventKit.JsonAsync(invalid))["errors"]!.AsObject().Select(e => e.Key)
            .Should().BeEquivalentTo("condition.all[0].field", "condition.all[0].op");

        var highValue = await kit.PolicyAsync(ApprovalKit.HighValue, minApprovals: 2, sortOrder: 10, name: "High-value manual event");

        // Above the threshold: the high-value policy (2 approvals).
        var big = await kit.PreparedEventAsync(totalLimit: "2000000.00", withEquipment: false);
        await kit.ItemAsync(big.EventId, "Catering", 1m, "1500000.00");
        var bigRequest = await EventKit.JsonAsync(await kit.SubmitAsync(big.EventId));
        bigRequest["request"]!["policyId"]!.GetValue<Guid>().Should().Be(highValue);
        bigRequest["request"]!["minApprovals"]!.GetValue<int>().Should().Be(2);
        bigRequest["request"]!["requiredRole"]!.GetValue<string>().Should().Be("EventApprover");

        // At or below it: the seeded "Manual event" policy (1 approval).
        var small = await kit.PreparedEventAsync(withEquipment: false);
        var smallRequest = await EventKit.JsonAsync(await kit.SubmitAsync(small.EventId));
        smallRequest["request"]!["policyName"]!.GetValue<string>().Should().Be("Manual event");
        smallRequest["request"]!["minApprovals"]!.GetValue<int>().Should().Be(1);

        // Requests copy the role and quorum: they keep them when the policy changes later.
        (await kit.CountAsync($"SELECT count(*) FROM approval_requests WHERE event_id = '{big.EventId}' AND min_approvals = 2 AND policy_id = '{highValue}'"))
            .Should().Be(1);

        // No active ManualEvent policy: 409 and a warning in the log.
        await fixture.Database.ExecuteAsync("UPDATE approval_policies SET is_active = false WHERE applies_to = 'ManualEvent'");
        try
        {
            var none = await kit.PreparedEventAsync(withEquipment: false);
            await EventKit.ShouldBeProblemAsync(await kit.SubmitAsync(none.EventId), HttpStatusCode.Conflict, "no-approval-policy");
            (await kit.EventStatusAsync(none.EventId)).Should().Be("Draft");
            fixture.Logs.Lines.Should().Contain(l => l.Contains("No active", StringComparison.Ordinal) && l.Contains(none.EventId.ToString(), StringComparison.Ordinal));
        }
        finally
        {
            await fixture.Database.ExecuteAsync("UPDATE approval_policies SET is_active = true WHERE applies_to = 'ManualEvent'");
        }
    }
}
