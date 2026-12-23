using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Ai;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// AI API contract v1 (docs/adr/0004-ai-api-contract-v1.md). Planning requests, workflows, proposals, their validation
/// and the organizer's accept and reject are real; execution is defined (its OpenAPI shape is frozen) and answers 501
/// <c>ai-not-enabled</c> until Phase 17. Authorization runs first, so the permission sweep and 403/401 behave as they will later.
/// </summary>
internal static class AiEndpoints
{
    private const string NotEnabledTitle = "AI proposals are never executed automatically. Review the proposal and apply its changes through the normal screens.";

    private static readonly string ReadEvent = PermissionPolicies.AnyOf(Permissions.Events.ReadOwn, Permissions.Events.ReadAny);
    private static void MapVenueShortlist(IEndpointRouteBuilder app)
    {
        var shortlist = app.MapV1("/events/{eventId:guid}/venue-shortlist").WithTags("AI venue shortlist");

        shortlist.MapGet("/", async (Guid eventId, int? attendees, int? budgetSharePercent, string[]? feature, int? setupMinutes,
                int? teardownMinutes, string? source, VenueShortlistService service, CancellationToken ct) =>
            {
                if (source is not (null or "rules" or "latest"))
                {
                    throw ProblemException.Validation("source", "The source must be rules or latest.");
                }

                var filters = new VenueShortlistFilters(attendees, budgetSharePercent, feature ?? [], setupMinutes ?? 0, teardownMinutes ?? 0);
                return TypedResults.Ok(await service.GetAsync(eventId, filters, rulesOnly: source == "rules", ct));
            })
            .RequireAuthorization(ReadEvent)
            .WithName("GetVenueShortlist")
            .WithSummary("The venue shortlist for the event's window. source=rules is always the rule-based list; otherwise the latest validated AI shortlist (availability checked now), else the rule-based list with the AI state. Nothing is reserved.")
            .Produces<VenueShortlistResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        shortlist.MapPost("/runs", async (Guid eventId, VenueShortlistRunInput input, VenueShortlistService service, CancellationToken ct) =>
            {
                var result = await service.QueueRunAsync(eventId, input ?? new VenueShortlistRunInput(), ct);
                return TypedResults.Accepted($"/api/v1/ai/runs/{result.RunId}", result);
            })
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .RequireRateLimiting(RateLimitPolicies.AiRuns)
            .WithName("QueueVenueShortlistRun")
            .WithSummary("Asks the venue agent to improve the shortlist (own events, planning.submit_own). 409 no-candidates when the rule-based search finds none, 409 while another run is active, 501 ai-not-enabled when the AI service is not configured. The agent only ranks the backend's candidates; holding a venue stays a separate, human action.")
            .Produces<VenueShortlistRunResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
    }

    private static readonly string UpdateEventPolicy = PermissionPolicies.AnyOf(Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny);

    private static void MapResourceProposal(IEndpointRouteBuilder app)
    {
        var resources = app.MapV1("/events/{eventId:guid}/resource-proposal").WithTags("AI equipment list");

        resources.MapGet("/", async (Guid eventId, int? attendees, int? setupMinutes, int? teardownMinutes, string[]? need, string? source,
                ResourcePlanService service, CancellationToken ct) =>
            {
                if (source is not (null or "rules" or "latest"))
                {
                    throw ProblemException.Validation("source", "The source must be rules or latest.");
                }

                var needs = (need ?? []).Select(ParseNeed).ToList();
                var filters = new ResourceFilters(attendees, setupMinutes ?? 0, teardownMinutes ?? 0, needs);
                return TypedResults.Ok(await service.GetAsync(eventId, filters, rulesOnly: source == "rules", ct));
            })
            .RequireAuthorization(ReadEvent)
            .WithName("GetResourceProposal")
            .WithSummary("The equipment list for the event's window: one line per need (from the newest plan, the planning request and the optional need=Category[:quantity] parameters), with catalog items, quantities, availability at the exact peak, shortages and backend-computed LKR costs. source=rules is always the rule-based list; otherwise the latest validated AI list (availability read now), else the rule-based list with the AI state. Nothing is held.")
            .Produces<ResourceProposalResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        resources.MapPost("/runs", async (Guid eventId, ResourceRunInput input, ResourcePlanService service, CancellationToken ct) =>
            {
                var result = await service.QueueRunAsync(eventId, input ?? new ResourceRunInput(), ct);
                return TypedResults.Accepted($"/api/v1/ai/runs/{result.RunId}", result);
            })
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .RequireRateLimiting(RateLimitPolicies.AiRuns)
            .WithName("QueueResourceRun")
            .WithSummary("Asks the resource agent to improve the equipment list (own events, planning.submit_own). 409 no-candidates when there is no need or no matching item, 409 while another resource run is active (a venue or planning run may run at the same time), 501 ai-not-enabled when the AI service is not configured. The agent only chooses among the backend's catalog items; holding equipment stays a separate, human action.")
            .Produces<ResourceRunResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);

        resources.MapPost("/allocations", async (Guid eventId, ResourceAllocationRequest request, ResourcePlanService service,
                CancellationToken ct) => TypedResults.Ok(await service.AllocateAsync(eventId, request, ct)))
            .RequireAuthorization(UpdateEventPolicy)
            .RequireIdempotencyKey<ResourceAllocationRequest>()
            .WithName("RequestResourceAllocations")
            .WithSummary("Requests holds for need lines of the list, each line on its own through the allocation service (the event's own organizer; Idempotency-Key required). Every line has an outcome: held (with its holds and expiry), shortage (409 insufficient-stock for that line) or refused (the problem type and title); a line that is not held changes nothing and does not affect the others. Nothing is confirmed here: a resource manager confirms the holds.")
            .Produces<ResourceAllocationResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static readonly string ReadBudgetPolicy = PermissionPolicies.AnyOf(
        Permissions.Budgets.ManageOwn, Permissions.Budgets.ReadAny, Permissions.Budgets.ManageAny);

    private static void MapBudgetCheck(IEndpointRouteBuilder app)
    {
        var budget = app.MapV1("/events/{eventId:guid}/budget-check").WithTags("AI budget check");

        budget.MapGet("/", async (Guid eventId, string? source, BudgetAdviceService service, CancellationToken ct) =>
            {
                if (source is not (null or "rules" or "latest"))
                {
                    throw ProblemException.Validation("source", "The source must be rules or latest.");
                }

                return TypedResults.Ok(await service.GetAsync(eventId, rulesOnly: source == "rules", ct));
            })
            .RequireAuthorization(ReadBudgetPolicy)
            .WithName("GetBudgetCheck")
            .WithSummary("The budget compliance check: every rule's current backend result, a template explanation per rule, closed candidate fixes with their recomputed effect, and the approval outlook. source=rules is always the rule-based check; otherwise the latest validated AI advice when it still matches the budget, else the rule-based check with the AI state. The backend's rule results are the only authority; nothing is changed.")
            .Produces<BudgetCheckResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        budget.MapPost("/runs", async (Guid eventId, BudgetAdviceService service, CancellationToken ct) =>
            {
                var result = await service.QueueRunAsync(eventId, ct);
                return TypedResults.Accepted($"/api/v1/ai/runs/{result.RunId}", result);
            })
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .RequireRateLimiting(RateLimitPolicies.AiRuns)
            .WithName("QueueBudgetRun")
            .WithSummary("Asks the budget agent to explain the rules and rank the backend's candidate fixes (own events in Draft or ChangesRequested, planning.submit_own). 409 no-candidates when every rule passes, 409 while another budget run is active, 429 ai-event-cap when the event's daily AI run cap is reached, 501 ai-not-enabled when the AI service is not configured. The agent never changes the budget.")
            .Produces<BudgetRunResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status501NotImplemented);

        budget.MapPost("/fixes", async (Guid eventId, BudgetFixApplyRequest request, BudgetAdviceService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ApplyFixAsync(eventId, request, ct)))
            .RequireAuthorization(Permissions.Budgets.ManageOwn)
            .RequireIdempotencyKey<BudgetFixApplyRequest>()
            .WithName("ApplyBudgetFix")
            .WithSummary("Applies one candidate fix through the budget service (the event's own organizer, budgets.manage_own; Idempotency-Key required). The fix must still be a candidate of the current budget and, when given, the fingerprint of the check the organizer saw must still match, else 409 stale-fix. The change is one audited budget change: all or nothing.")
            .Produces<BudgetFixApplyResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapWorkflow(IEndpointRouteBuilder app)
    {
        var flow = app.MapV1("/events/{eventId:guid}/ai-workflow").WithTags("AI workflow");

        flow.MapGet("/", async (Guid eventId, AiWorkflowService service, CancellationToken ct) => TypedResults.Ok(await service.GetAsync(eventId, ct)))
            .RequireAuthorization(ReadEvent)
            .WithName("GetEventAiWorkflow")
            .WithSummary("The guided AI-assisted setup of an event: the stages (plan, venue shortlist, equipment list, budget check) with their latest run, status and provenance, the human checkpoints read from the real plan, bookings and budget, the event's AI quota and a suggested next action. Derived from the runs; nothing advances by itself.")
            .Produces<AiWorkflowView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        flow.MapPost("/stages", async (Guid eventId, WorkflowStartRequest request, AiWorkflowService service, CancellationToken ct) =>
                TypedResults.Ok(await service.StartAsync(eventId, request, ct)))
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .RequireRateLimiting(RateLimitPolicies.AiRuns)
            .WithName("StartAiWorkflowStages")
            .WithSummary("Starts the named stages (venue_search, resource_search, budget_check) side by side, each through its own agent endpoint's rules. Every stage has its own outcome (started, or the reason it was refused); one refusal never stops another. 429 ai-event-cap is reported per stage.")
            .Produces<WorkflowStartResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        flow.MapPost("/cancel", async (Guid eventId, AiWorkflowService service, CancellationToken ct) => TypedResults.Ok(await service.CancelAllAsync(eventId, ct)))
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .WithName("CancelAiWorkflow")
            .WithSummary("Cancels every queued or running AI run of the event. Holds, allocations, accepted plans and budget lines are left exactly as they are; those are released by their own owners.")
            .Produces<WorkflowCancelResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapV1("/approvals").WithTags("AI workflow")
            .MapGet("/{id:guid}/ai-assistance", async (Guid id, ApprovalAssistanceService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .RequireAuthorization(Permissions.Approvals.DecideAssigned)
            .WithName("GetApprovalAiAssistance")
            .WithSummary("What AI took part in the event behind an approval request: the runs that took place, the human actions that used AI output (from the audit trail) and the AI's rule explanations. The rule results of the request stay the only compliance verdict. Visibility follows the approval detail.")
            .Produces<ApprovalAssistance>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static ResourceNeedEntry ParseNeed(string text)
    {
        var at = text.LastIndexOf(':');
        if (at > 0 && int.TryParse(text[(at + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var quantity))
        {
            return new ResourceNeedEntry(text[..at], quantity);
        }

        return new ResourceNeedEntry(text);
    }

    private static readonly string ReadProposals = PermissionPolicies.AnyOf(Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny);
    private static readonly string ExecuteProposals =
        PermissionPolicies.AnyOf(Permissions.Proposals.ExecuteOwn, Permissions.Proposals.ExecuteAny);

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        MapVenueShortlist(app);
        MapResourceProposal(app);
        MapBudgetCheck(app);
        MapWorkflow(app);
        var planning = app.MapV1("/events/{eventId:guid}/planning-requests").WithTags("AI planning");

        planning.MapPost("/", async (Guid eventId, PlanningRequestInput input, PlanningRequestService service, CancellationToken ct) =>
            {
                var result = await service.SaveAsync(eventId, input.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/events/{eventId}/planning-requests", result);
            })
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .Validate<PlanningRequestInput>()
            .RequireRateLimiting(RateLimitPolicies.AiRuns)
            .WithName("SubmitPlanningRequest")
            .WithSummary("Saves a new version of the event's planning request (own events, planning.submit_own; Draft, ChangesRequested or PlanningFailed, else 409 invalid-state). The budget limit must be in the platform currency (422 currency-not-allowed). aiStatus is queued with a workflowId when the AI service is configured, else not-enabled; a newer request cancels the active run. The event status does not change.")
            .Produces<PlanningRequestResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        planning.MapGet("/", async (Guid eventId, PlanningRequestService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(eventId, ct)))
            .RequireAuthorization(ReadEvent)
            .WithName("ListPlanningRequests")
            .WithSummary("Every saved version of the event's planning request, newest first.")
            .Produces<IReadOnlyList<EventRequestResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        var workflows = app.MapV1("/ai/workflows").WithTags("AI planning");
        workflows.MapGet("/{id:guid}", async (Guid id, AiRunService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetWorkflowAsync(id, ct)))
            .RequireAuthorization(ReadProposals)
            .WithName("GetAiWorkflow")
            .WithSummary("A planning workflow and its status.")
            .Produces<AiWorkflowResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
        workflows.MapGet("/{id:guid}/steps", async (Guid id, AiRunService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListStepsAsync(id, ct)))
            .RequireAuthorization(ReadProposals)
            .WithName("ListAiWorkflowSteps")
            .WithSummary("The agent steps of a workflow, in order.")
            .Produces<IReadOnlyList<AiWorkflowStepResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status501NotImplemented);

        var proposals = app.MapV1("/proposals").WithTags("AI planning");
        proposals.MapGet("/{id:guid}", async (Guid id, ProposalReviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .RequireAuthorization(ReadProposals)
            .WithName("GetProposal")
            .WithSummary("A proposal (ProposalV1, schemaVersion 1.0) with its validation results; your own events', or any with proposals.read_any.")
            .Produces<ProposalV1>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        proposals.MapGet("/{id:guid}/validation", async (Guid id, ProposalReviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ValidationAsync(id, ct)))
            .RequireAuthorization(ReadProposals)
            .WithName("GetProposalValidation")
            .WithSummary("The backend's per-rule validation of a proposal. Valid = no blocking rule failed.")
            .Produces<ProposalValidationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        proposals.MapPost("/{id:guid}/accept", async (Guid id, ProposalReviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.AcceptAsync(id, ct)))
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .WithName("AcceptProposal")
            .WithSummary("Accepts a validated proposal of your own event (planning.submit_own and events.update_own; Draft, ChangesRequested or PlanningFailed). Applies only what can be applied deterministically (the budget outline, as lines of an existing budget); the rest stays proposal-only. The event status does not change and nothing is booked or sent for approval. Audited with before and after. Approved means accepted by the organizer, not approval of the event.")
            .Produces<ProposalReviewResult>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        proposals.MapPost("/{id:guid}/reject", async (Guid id, RejectProposalInput input, ProposalReviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.RejectAsync(id, input?.Reason ?? "", ct)))
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .WithName("RejectProposal")
            .WithSummary("Rejects a validated proposal of your own event, with a reason. Nothing is applied. Audited.")
            .Produces<ProposalReviewResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        proposals.MapPost("/{id:guid}/execute", (Guid id, ExecuteProposalInput input) => NotEnabled())
            .RequireAuthorization(ExecuteProposals)
            .Validate<ExecuteProposalInput>()
            .RequireIdempotencyKey<ExecuteProposalInput>()
            .WithName("ExecuteProposal")
            .WithSummary("Not available by design: an AI proposal is never executed automatically. It is reviewed (accept/reject) and its changes are applied through the normal, separately authorized screens and commands. Always answers 501 ai-not-enabled; the contract (Idempotency-Key, proposalVersion) is reserved.")
            .Produces<ProposalExecutionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);

        return app;
    }

    private static IResult NotEnabled() => throw new ProblemException(StatusCodes.Status501NotImplemented, ProblemTypes.AiNotEnabled, NotEnabledTitle);
}
