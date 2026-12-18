using EventFlow.Domain.Ai;

namespace EventFlow.Infrastructure.Ai;

// The equipment list of an event: what the organizer asks for, what the backend computes, and what the AI service adds.
// The backend owns every fact (needs, candidate items, availability at the exact peak, prices, costs, quantities' band).
// The model only chooses among the supplied catalog items, suggests quantities inside a band the backend sets, and
// writes a short reason, caveats and a substitution note.

/// <summary>Where a need line came from.</summary>
public static class ResourceSources
{
    public const string Plan = "plan";
    public const string Request = "request";
    public const string Organizer = "organizer";
}

/// <summary>What the organizer may add or tune. Everything else comes from the event and its planning proposal.</summary>
public sealed record ResourceFilters(
    int? Attendees = null, int SetupMinutes = 0, int TeardownMinutes = 0, IReadOnlyList<ResourceNeedEntry>? Needs = null);

/// <summary>A need the organizer typed: a category or item as they would say it, and optionally how many.</summary>
public sealed record ResourceNeedEntry(string Category, int? Quantity = null, string? Notes = null);

/// <summary>One need after normalisation: a stable key, a label, a quantity if one was given, and where it came from.</summary>
public sealed record ResourceNeed(string Key, string Label, int? RequestedQuantity, string Source, string? Notes);

/// <summary>The quantities the model may suggest for a need: the backend's baseline widened by a documented percentage.</summary>
public sealed record ResourceBand(int Min, int Max);

/// <summary>
/// One chosen catalog item of a need line. Facts, availability and costs are the backend's; <c>reason</c>, <c>caveats</c>
/// and <c>substitutionNote</c> are the model's (null for a rule-based list). <c>shortage</c> is what is missing at the
/// exact peak of overlapping Confirmed and unexpired Held allocations.
/// </summary>
public sealed record ResourceItem(
    Guid EquipmentId, int Rank, string Name, string Sku, string Category, bool IsSerialized, int Quantity, int Capacity, int PeakDemand,
    int Available, int Shortage, string DailyRate, int Days, string LineCost, string Currency, int HeldByEvent, string? Reason,
    IReadOnlyList<string> Caveats, string? SubstitutionNote, string Availability);

/// <summary>A catalog item that matched the need but was not chosen.</summary>
public sealed record ResourceAlternative(
    Guid EquipmentId, string Name, string Category, bool IsSerialized, int Available, string DailyRate, string Currency);

public static class ResourceLineStatuses
{
    public const string Ok = "ok";
    public const string Shortage = "shortage";
    public const string NoCandidates = "no_candidates";
}

public static class ResourceAvailabilityStates
{
    public const string Available = "available";
    public const string Short = "short";
}

/// <summary>A need line with its chosen items. <c>lineTotal</c> is the backend's sum of the item costs.</summary>
public sealed record ResourceLine(
    string NeedKey, string Label, string Source, string? Notes, int BaselineQuantity, ResourceBand Band, int? RequestedQuantity,
    IReadOnlyList<ResourceItem> Items, IReadOnlyList<ResourceAlternative> Alternatives, int Shortage, string LineTotal, string Status,
    string? Note);

/// <summary>The equipment section of a proposal (additive, optional in ProposalV1).</summary>
public sealed record ResourceProposalSection(
    string Provenance, TimeWindowDto Window, IReadOnlyList<ResourceLine> Lines, string? Note, ResourceFilters Filters);

public sealed record ResourceExclusions(int Considered, int Inactive, int OtherCurrency, int NoMatch);

/// <summary>GET /events/{id}/resource-proposal. <c>stale</c>: availability or the event window changed; ask again.</summary>
public sealed record ResourceProposalResponse(
    Guid EventId, string Provenance, TimeWindowDto Window, string Currency, int Attendees, IReadOnlyList<ResourceLine> Lines,
    string GrandTotal, int TotalShortage, ResourceExclusions Exclusions, string? Note, AiAssistState Ai, ResourceFilters Filters, bool Stale,
    DateTime ComputedAt);

/// <summary>POST /events/{id}/resource-proposal/runs: the same filters as the rule-based list.</summary>
public sealed record ResourceRunInput(
    int? Attendees = null, int SetupMinutes = 0, int TeardownMinutes = 0, IReadOnlyList<ResourceNeedEntry>? Needs = null);

public sealed record ResourceRunResult(Guid RunId, int Needs, int Candidates);

/// <summary>One item of an allocation request (the quantity may have been edited by the organizer).</summary>
public sealed record ResourceAllocationItem(Guid EquipmentId, int Quantity);

/// <summary>One need line to hold: the items of that line. A line is held all or nothing.</summary>
public sealed record ResourceAllocationLine(string NeedKey, IReadOnlyList<ResourceAllocationItem> Items);

/// <summary>POST /events/{id}/resource-proposal/allocations. The window and filters are those of the displayed list.</summary>
public sealed record ResourceAllocationRequest(
    IReadOnlyList<ResourceAllocationLine> Lines, int SetupMinutes = 0, int TeardownMinutes = 0);

public static class ResourceOutcomes
{
    public const string Held = "held";
    public const string Shortage = "shortage";
    public const string Refused = "refused";
}

/// <summary>What happened to one line. A refused or short line did not change anything; the other lines are independent.</summary>
public sealed record ResourceLineOutcome(
    string NeedKey, string Outcome, IReadOnlyList<AllocationHold> Holds, string? Total, string? Problem, string? Message);

public sealed record AllocationHold(Guid AllocationId, Guid EquipmentId, string EquipmentName, int Quantity, DateTime? HoldExpiresAt, string Cost);

public sealed record ResourceAllocationResponse(
    Guid EventId, IReadOnlyList<ResourceLineOutcome> Lines, int Held, int NotHeld);

// ---- What the model sends back (POST /ai/proposals, resourceProposal) ----------------------------------------------

/// <summary><c>estimatedCost</c> exists only so that a model-supplied cost is seen and refused; it is never used.</summary>
public sealed record ResourceChoiceInput(
    Guid EquipmentId, int Quantity, string Reason, IReadOnlyList<string>? Caveats = null, string? SubstitutionNote = null,
    string? EstimatedCost = null);

public sealed record ResourceLineInput(string NeedKey, IReadOnlyList<ResourceChoiceInput> Choices, string? Note = null);

public sealed record ResourceProposalInput(IReadOnlyList<ResourceLineInput> Lines, string? Note = null);

// ---- What the backend gives the AI service for a resource run (inside POST /v1/runs) --------------------------

public sealed record AiResourceEvent(string Title, string? Description, int ExpectedAttendance, string TimeZone, string Currency);

/// <summary>A catalog item as the model sees it. <c>description</c> is written by staff: untrusted text, already scrubbed.</summary>
public sealed record AiResourceCandidate(
    Guid EquipmentId, string Name, string Category, string? Description, bool IsSerialized, int Capacity, int Available, string DailyRate,
    string Currency);

public sealed record AiResourceNeed(
    string Key, string Label, string? Notes, int BaselineQuantity, ResourceBand Band, IReadOnlyList<AiResourceCandidate> Candidates);

public sealed record AiResourceRunInput(AiResourceEvent Event, TimeWindowDto Window, IReadOnlyList<AiResourceNeed> Needs);
