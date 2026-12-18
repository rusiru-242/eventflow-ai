namespace EventFlow.Domain.Ai;

/// <summary>The values of <c>ai_workflows.kind</c> (a CHECK constraint lists them).</summary>
public static class AiWorkflowKinds
{
    public const string Planning = "planning";
    public const string VenueSearch = "venue_search";
    public const string ResourceSearch = "resource_search";
    public const string BudgetCheck = "budget_check";

    public static readonly IReadOnlyList<string> All = [Planning, VenueSearch, ResourceSearch, BudgetCheck];
}
