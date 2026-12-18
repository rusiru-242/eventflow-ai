using EventFlow.Domain.Ai;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Infrastructure.Ai;

// The venue shortlist: what the organizer asks for, what the backend computes, and what the AI service adds.
// The backend owns every fact (capacity, availability, price, features, totals). The model only adds a soft-fit score
// from 0 to 5, a short reason and caveats for a venue that is already in the backend's candidate list.

/// <summary>Where a shortlist came from. The UI does not care: it is the same shape either way.</summary>
public static class ShortlistProvenance
{
    public const string RuleBased = "rule_based";
    public const string AiAssisted = "ai_assisted";
}

/// <summary>What the organizer may tune. Everything else comes from the event.</summary>
public sealed record VenueShortlistFilters(
    int? Attendees = null, int? BudgetSharePercent = null, IReadOnlyList<string>? RequiredFeatures = null, int SetupMinutes = 0,
    int TeardownMinutes = 0);

/// <summary>Deterministic points: capacity 0–40, price 0–30, features 0–30; <see cref="Total"/> is their sum (0–100).</summary>
public sealed record VenueFit(int Capacity, int Price, int Features, int Total);

/// <summary>One venue of a shortlist. Facts and totals are the backend's; <c>modelSoftFit</c>, reason and caveats are the model's.</summary>
public sealed record VenueShortlistEntry(
    Guid VenueId, int Rank, string Name, string City, int Capacity, IReadOnlyList<string> FeatureCodes, PriceEstimate Price,
    VenueFit Fit, IReadOnlyList<string> MatchedFeatures, IReadOnlyList<string> MissingFeatures, decimal Score,
    decimal? ModelSoftFit, string? Reason, IReadOnlyList<string> Caveats, string Availability);

/// <summary>Why venues did not make the list. Each venue is counted once, under the first reason that applies.</summary>
public sealed record VenueExclusions(int Considered, int Booked, int OtherCurrency, int TooSmall, int TooLarge, int OverBudget);

/// <summary>The shortlist section of a proposal (additive, optional in ProposalV1).</summary>
public sealed record VenueShortlistSection(
    string Provenance, TimeWindowDto Window, IReadOnlyList<VenueShortlistEntry> Entries, string? Note, VenueShortlistFilters Filters);

public static class VenueAvailabilityStates
{
    public const string Available = "available";
    public const string Unavailable = "unavailable";
}

/// <summary>The AI side of a shortlist, for the UI: <c>none</c>, <c>not_enabled</c>, <c>queued</c>, <c>running</c>, <c>ready</c>, <c>rejected</c> or <c>failed</c>.</summary>
public sealed record AiAssistState(string State, Guid? RunId, Guid? ProposalId, string? Message);

/// <summary>GET /events/{id}/venue-shortlist. <c>stale</c>: some venue is no longer free; ask again.</summary>
public sealed record VenueShortlistResponse(
    Guid EventId, string Provenance, TimeWindowDto Window, string Currency, int Attendees, string? BudgetCeiling,
    IReadOnlyList<VenueShortlistEntry> Entries, VenueExclusions Exclusions, string? Note, AiAssistState Ai,
    VenueShortlistFilters Filters, bool Stale, DateTime ComputedAt);

/// <summary>POST /events/{id}/venue-shortlist/runs: the same filters as the rule-based search.</summary>
public sealed record VenueShortlistRunInput(
    int? Attendees = null, int? BudgetSharePercent = null, IReadOnlyList<string>? RequiredFeatures = null, int SetupMinutes = 0,
    int TeardownMinutes = 0);

public sealed record VenueShortlistRunResult(Guid RunId, int Candidates);

// ---- What the model sends back (POST /ai/proposals, venueShortlist) --------------------------------------------

/// <summary><c>estimatedCost</c> exists only so that a model-supplied cost is seen and refused; it is never used.</summary>
public sealed record VenueScoreInput(
    Guid VenueId, decimal SoftFit, string Reason, IReadOnlyList<string>? Caveats = null, string? EstimatedCost = null);

public sealed record VenueShortlistInput(IReadOnlyList<VenueScoreInput> Scores, string? Note = null);

// ---- What the backend gives the AI service for a venue run (inside POST /v1/runs) ------------------------------

public sealed record AiVenueEvent(
    string Title, string? Description, string? Category, int ExpectedAttendance, string TimeZone, string Currency, string? BudgetCeiling);

/// <summary>A candidate as the model sees it. <c>description</c> is written by the venue's manager: untrusted text, already scrubbed.</summary>
public sealed record AiVenueCandidate(
    Guid VenueId, string Name, string City, int Capacity, IReadOnlyList<string> Features, string? Description, string Price,
    string Currency, int DeterministicScore, IReadOnlyList<string> MissingFeatures);

public sealed record AiVenueRunInput(
    AiVenueEvent Event, TimeWindowDto Window, VenueShortlistFilters Filters, IReadOnlyList<AiVenueCandidate> Candidates);

// ---- The run's kind -------------------------------------------------------------------------------------------

public static class AiRunKinds
{
    public const string Planning = AiWorkflowKinds.Planning;
    public const string VenueSearch = AiWorkflowKinds.VenueSearch;
    public const string ResourceSearch = AiWorkflowKinds.ResourceSearch;

    /// <summary>The step that marks a venue run and carries its candidate set (<c>ai_workflow_steps.summary</c>).</summary>
    public const string VenueStepKey = "venue_search";

    public const string VenueStepAgent = "venue";
}
