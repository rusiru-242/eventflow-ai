using System.Globalization;
using System.Text.Json;
using EventFlow.Application.Common;
using EventFlow.Domain.Budgeting;
using EventFlow.Infrastructure.Auth;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.Infrastructure.Budgeting;

/// <summary>
/// Budget rules (budget_rules.manage; reading also budgets.read_any). Parameters are validated per rule type
/// (422 <c>invalid-rule-parameters</c> with field errors) and stored in canonical form. Rules are never deleted:
/// set <c>isActive</c> to false. The code is fixed once created.
/// </summary>
public sealed class BudgetRuleService(EventFlowDbContext db, ICurrentUserAccessor currentUser, AuditWriter audit)
{
    public async Task<IReadOnlyList<BudgetRuleResponse>> ListAsync(CancellationToken ct) =>
        (await db.BudgetRules.AsNoTracking().OrderBy(r => r.Code).ToListAsync(ct)).Select(ToResponse).ToList();

    public async Task<BudgetRuleResponse> GetAsync(Guid id, CancellationToken ct) =>
        ToResponse(await db.BudgetRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct)
                   ?? throw ProblemException.NotFound("The budget rule does not exist."));

    public async Task<BudgetRuleResponse> CreateAsync(string code, BudgetRuleCommand command, CancellationToken ct)
    {
        var parameters = Canonical(command);
        var normalized = code.Trim();
        if (await db.BudgetRules.AnyAsync(r => r.Code == normalized, ct))
        {
            throw DuplicateCode(normalized);
        }

        var rule = new BudgetRule
        {
            Code = normalized, Name = command.Name.Trim(), RuleType = command.RuleType, Parameters = parameters,
            Severity = command.Severity, IsActive = command.IsActive,
        };
        db.BudgetRules.Add(rule);
        audit.Add(BudgetAuditActions.RuleCreated, BudgetAuditActions.RuleEntity, rule.Id.ToString(), currentUser.UserId,
            new { rule.Code, ruleType = rule.RuleType.ToString(), severity = rule.Severity.ToString(), rule.IsActive, parameters });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex, "ux_budget_rules_code"))
        {
            throw DuplicateCode(normalized);
        }

        return ToResponse(rule);
    }

    public async Task<BudgetRuleResponse> UpdateAsync(Guid id, BudgetRuleCommand command, uint? version, CancellationToken ct)
    {
        var parameters = Canonical(command);
        var rule = await db.BudgetRules.FirstOrDefaultAsync(r => r.Id == id, ct)
                   ?? throw ProblemException.NotFound("The budget rule does not exist.");
        if (version is { } expected && expected != rule.RowVersion)
        {
            throw new ProblemException(412, ProblemTypes.PreconditionFailed, "The budget rule was changed by someone else. Reload it and try again.");
        }

        var before = new { ruleType = rule.RuleType.ToString(), severity = rule.Severity.ToString(), rule.IsActive, parameters = rule.Parameters };
        rule.Name = command.Name.Trim();
        rule.RuleType = command.RuleType;
        rule.Parameters = parameters;
        rule.Severity = command.Severity;
        rule.IsActive = command.IsActive;
        audit.Add(BudgetAuditActions.RuleChanged, BudgetAuditActions.RuleEntity, rule.Id.ToString(), currentUser.UserId,
            new { rule.Code, from = before, to = new { ruleType = rule.RuleType.ToString(), severity = rule.Severity.ToString(), rule.IsActive, parameters } });
        await db.SaveChangesAsync(ct);
        return ToResponse(rule);
    }

    private static string Canonical(BudgetRuleCommand command)
    {
        var json = command.Parameters.ValueKind == JsonValueKind.Undefined ? "{}" : command.Parameters.GetRawText();
        var parsed = BudgetRuleParameters.Parse(command.RuleType, json, out var errors);
        return parsed is null
            ? throw new ProblemException(422, ProblemTypes.InvalidRuleParameters, $"The parameters are not valid for a {command.RuleType} rule.",
                new Dictionary<string, object?> { ["errors"] = errors })
            : BudgetRuleParameters.ToJson(command.RuleType, parsed);
    }

    private static ProblemException DuplicateCode(string code) =>
        ProblemException.Conflict(ProblemTypes.DuplicateCode, $"A budget rule with code {code} already exists.");

    private static BudgetRuleResponse ToResponse(BudgetRule r) => new(
        r.Id, r.Code, r.Name, r.RuleType, JsonSerializer.Deserialize<JsonElement>(r.Parameters), r.Severity, r.IsActive,
        r.CreatedAt, r.UpdatedAt, r.RowVersion.ToString(CultureInfo.InvariantCulture));
}
