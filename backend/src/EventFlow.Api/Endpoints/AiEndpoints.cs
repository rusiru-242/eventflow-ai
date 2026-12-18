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
    private const string NotEnabledTitle = "Proposal review and execution are not enabled yet. They arrive in Phase 17; use the manual path meanwhile.";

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
            .WithName("QueueVenueShortlistRun")
            .WithSummary("Asks the venue agent to improve the shortlist (own events, planning.submit_own). 409 no-candidates when the rule-based search finds none, 409 while another run is active, 501 ai-not-enabled when the AI service is not configured. The agent only ranks the backend's candidates; holding a venue stays a separate, human action.")
            .Produces<VenueShortlistRunResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
    }

    private static readonly string ReadProposals = PermissionPolicies.AnyOf(Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny);
    private static readonly string ExecuteProposals =
        PermissionPolicies.AnyOf(Permissions.Proposals.ExecuteOwn, Permissions.Proposals.ExecuteAny);

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        MapVenueShortlist(app);
        var planning = app.MapV1("/events/{eventId:guid}/planning-requests").WithTags("AI planning");

        planning.MapPost("/", async (Guid eventId, PlanningRequestInput input, PlanningRequestService service, CancellationToken ct) =>
            {
                var result = await service.SaveAsync(eventId, input.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/events/{eventId}/planning-requests", result);
            })
            .RequireAuthorization(Permissions.Planning.SubmitOwn)
            .Validate<PlanningRequestInput>()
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
            .WithSummary("Runs an approved proposal through the same validated commands as the manual path (needs Idempotency-Key and the approved proposalVersion). 501 ai-not-enabled until Phase 17.")
            .Produces<ProposalExecutionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);

        return app;
    }

    private static IResult NotEnabled() => throw new ProblemException(StatusCodes.Status501NotImplemented, ProblemTypes.AiNotEnabled, NotEnabledTitle);
}
