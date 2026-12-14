using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Ai;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// AI API contract v1 (docs/adr/0004-ai-api-contract-v1.md). Planning requests and workflows are real; proposals,
/// validation and execution are defined (their OpenAPI shapes are frozen) and answer 501 <c>ai-not-enabled</c> until
/// Phase 17. Authorization runs first, so the permission sweep and 403/401 behave as they will later.
/// </summary>
internal static class AiEndpoints
{
    private const string NotEnabledTitle = "Proposal review and execution are not enabled yet. They arrive in Phase 17; use the manual path meanwhile.";

    private static readonly string ReadEvent = PermissionPolicies.AnyOf(Permissions.Events.ReadOwn, Permissions.Events.ReadAny);
    private static readonly string ReadProposals = PermissionPolicies.AnyOf(Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny);
    private static readonly string ExecuteProposals =
        PermissionPolicies.AnyOf(Permissions.Proposals.ExecuteOwn, Permissions.Proposals.ExecuteAny);

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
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
        proposals.MapGet("/{id:guid}", (Guid id) => NotEnabled())
            .RequireAuthorization(ReadProposals)
            .WithName("GetProposal")
            .WithSummary("A proposal (ProposalV1, schemaVersion 1.0). 501 ai-not-enabled until Phase 17.")
            .Produces<ProposalV1>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
        proposals.MapGet("/{id:guid}/validation", (Guid id) => NotEnabled())
            .RequireAuthorization(ReadProposals)
            .WithName("GetProposalValidation")
            .WithSummary("The backend's validation of a proposal. 501 ai-not-enabled until Phase 17.")
            .Produces<ProposalValidationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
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
