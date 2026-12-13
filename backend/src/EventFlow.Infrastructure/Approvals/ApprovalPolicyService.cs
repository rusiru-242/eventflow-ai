using System.Globalization;
using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Approvals;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Approvals;

/// <summary>
/// Approval policies (approval_policies.manage). The condition is validated with <see cref="PolicyCondition"/>
/// (422 <c>invalid-condition</c> with the path of each error); the required role is given by name. Policies are never
/// deleted: set <c>isActive</c> to false. Routing takes the first active match by sort order (<see cref="ApprovalPolicySelector"/>).
/// </summary>
public sealed class ApprovalPolicyService(EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit)
{
    public const int MaxMinApprovals = 10;

    public async Task<IReadOnlyList<ApprovalPolicyResponse>> ListAsync(CancellationToken ct)
    {
        var policies = await db.ApprovalPolicies.AsNoTracking()
            .OrderBy(p => p.AppliesTo).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(ct);
        var roles = await RoleNamesAsync(policies.Select(p => p.RequiredRoleId), ct);
        return policies.Select(p => ToResponse(p, roles)).ToList();
    }

    public async Task<ApprovalPolicyResponse> GetAsync(Guid id, CancellationToken ct)
    {
        var policy = await db.ApprovalPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct)
                     ?? throw ProblemException.NotFound("The approval policy does not exist.");
        return ToResponse(policy, await RoleNamesAsync([policy.RequiredRoleId], ct));
    }

    public async Task<ApprovalPolicyResponse> CreateAsync(ApprovalPolicyCommand command, CancellationToken ct)
    {
        var condition = Condition(command.Condition);
        var roleId = await RoleIdAsync(command.RequiredRole, ct);
        var policy = new ApprovalPolicy
        {
            Name = command.Name.Trim(), AppliesTo = command.AppliesTo, Condition = condition, RequiredRoleId = roleId,
            MinApprovals = command.MinApprovals, SortOrder = command.SortOrder, IsActive = command.IsActive,
        };
        db.ApprovalPolicies.Add(policy);
        audit.Add(ApprovalAuditActions.PolicyCreated, ApprovalAuditActions.PolicyEntity, policy.Id.ToString(), currentUser.UserId, Snapshot(policy));
        await db.SaveChangesAsync(ct);
        return ToResponse(policy, await RoleNamesAsync([roleId], ct));
    }

    public async Task<ApprovalPolicyResponse> UpdateAsync(Guid id, ApprovalPolicyCommand command, uint? version, CancellationToken ct)
    {
        var condition = Condition(command.Condition);
        var roleId = await RoleIdAsync(command.RequiredRole, ct);
        var policy = await db.ApprovalPolicies.FirstOrDefaultAsync(p => p.Id == id, ct)
                     ?? throw ProblemException.NotFound("The approval policy does not exist.");
        if (version is { } expected && expected != policy.RowVersion)
        {
            throw new ProblemException(412, ProblemTypes.PreconditionFailed, "The approval policy was changed by someone else. Reload it and try again.");
        }

        var before = Snapshot(policy);
        policy.Name = command.Name.Trim();
        policy.AppliesTo = command.AppliesTo;
        policy.Condition = condition;
        policy.RequiredRoleId = roleId;
        policy.MinApprovals = command.MinApprovals;
        policy.SortOrder = command.SortOrder;
        policy.IsActive = command.IsActive;
        audit.Add(ApprovalAuditActions.PolicyChanged, ApprovalAuditActions.PolicyEntity, policy.Id.ToString(), currentUser.UserId,
            new { from = before, to = Snapshot(policy) });
        await db.SaveChangesAsync(ct);
        return ToResponse(policy, await RoleNamesAsync([roleId], ct));
    }

    private static object Snapshot(ApprovalPolicy p) => new
    {
        p.Name, appliesTo = p.AppliesTo.ToString(), p.Condition, p.RequiredRoleId, p.MinApprovals, p.SortOrder, p.IsActive,
    };

    /// <summary>Validates the condition and returns it as compact JSON.</summary>
    private static string Condition(JsonElement element)
    {
        var json = element.ValueKind == JsonValueKind.Undefined ? "{}" : element.GetRawText();
        return PolicyCondition.Parse(json, out var errors) is null
            ? throw new ProblemException(422, ProblemTypes.InvalidCondition, "The condition is not valid.",
                new Dictionary<string, object?> { ["errors"] = errors })
            : JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(json));
    }

    private async Task<Guid> RoleIdAsync(string name, CancellationToken ct) =>
        await db.Roles.AsNoTracking().Where(r => r.Name == name.Trim()).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
        ?? throw ProblemException.Validation("requiredRole", "There is no role with that name.");

    private async Task<Dictionary<Guid, string>> RoleNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Roles.AsNoTracking().Where(r => list.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name ?? "", ct);
    }

    private static ApprovalPolicyResponse ToResponse(ApprovalPolicy p, IReadOnlyDictionary<Guid, string> roles) => new(
        p.Id, p.Name, p.AppliesTo, JsonSerializer.Deserialize<JsonElement>(p.Condition), p.RequiredRoleId, roles.GetValueOrDefault(p.RequiredRoleId, ""),
        p.MinApprovals, p.SortOrder, p.IsActive, p.CreatedAt, p.UpdatedAt, p.RowVersion.ToString(CultureInfo.InvariantCulture));
}
