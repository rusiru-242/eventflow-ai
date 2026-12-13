using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Approvals;
using EventFlow.Infrastructure.Approvals;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// The manual approval path: submission (/events/{eventId}/submit-for-approval), the reviewers' inbox and decisions
/// (/approvals), scheduling (/events/{eventId}/schedule) and approval policies (/approval-policies).
/// </summary>
internal static class ApprovalEndpoints
{
    private static readonly string UpdateEvent = PermissionPolicies.AnyOf(Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny);
    private static readonly string Decide = PermissionPolicies.AnyOf(Permissions.Approvals.DecideAssigned, Permissions.Approvals.Override);

    public static IEndpointRouteBuilder MapApprovalEndpoints(this IEndpointRouteBuilder app)
    {
        MapEventActions(app);
        MapApprovals(app);
        MapPolicies(app);
        return app;
    }

    private static void MapEventActions(IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events/{eventId:guid}").WithTags("Approvals");

        events.MapPost("/submit-for-approval", async (Guid eventId, ApprovalService service, CancellationToken ct) =>
                TypedResults.Ok(await service.SubmitAsync(eventId, ct)))
            .RequireAuthorization(UpdateEvent)
            .WithName("SubmitForApproval")
            .WithSummary("Draft or ChangesRequested → UnderReview with a new approval request routed by the first matching ManualEvent policy (409 no-approval-policy). Needs dates, an active venue reservation covering them, a budget with at least one item and no Blocking rule failures (409 not-ready-for-approval lists problems and ruleFailures); Warnings are returned and recorded. Venue and equipment holds are extended to cover the review (Approvals:ReviewHoldDuration, capped by each hold's maximum).")
            .Produces<SubmissionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        events.MapPost("/schedule", async (Guid eventId, SchedulingService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ScheduleAsync(eventId, ct)))
            .RequireAuthorization(UpdateEvent)
            .WithName("ScheduleEvent")
            .WithSummary("Approved → Scheduled in one transaction: re-checks that the venue reservation and every active allocation are Confirmed and the budget has no Blocking failures (409 not-ready-to-schedule lists pending confirmations, problems and ruleFailures), locks the budget and writes event.scheduled. A second call answers 409 invalid-state.")
            .Produces<ScheduleResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapApprovals(IEndpointRouteBuilder app)
    {
        var approvals = app.MapV1("/approvals").WithTags("Approvals");

        approvals.MapGet("/", async (string? status, bool? mine, int? page, int? pageSize, ApprovalService service, CancellationToken ct) =>
            {
                var filter = new ApprovalListQuery(QueryParams.Enum<ApprovalRequestStatus>(status, "status"), mine ?? true);
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), ct));
            })
            .RequireAuthorization(Permissions.Approvals.DecideAssigned)
            .WithName("ListApprovals")
            .WithSummary("Approval requests for a role you hold, oldest first, never for events you organize. status filters; mine=false (with approvals.override) lists every request.")
            .Produces<PagedResponse<ApprovalSummary>>()
            .ProducesValidationProblem();

        approvals.MapGet("/{id:guid}", async (Guid id, ApprovalService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .RequireAuthorization(Permissions.Approvals.DecideAssigned)
            .WithName("GetApproval")
            .WithSummary("A request with its decisions, the event, the budget with the rules run now, the venue reservation and the allocations (the required role or approvals.override; else 404).")
            .Produces<ApprovalDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        approvals.MapPost("/{id:guid}/decisions", async (Guid id, DecisionInput input, ApprovalService service, CancellationToken ct) =>
                TypedResults.Ok(await service.DecideAsync(id, input.ToCommand(), ct)))
            .RequireAuthorization(Decide)
            .Validate<DecisionInput>()
            .WithName("DecideApproval")
            .WithSummary("Approve, Reject or RequestChanges (the last two need a comment). Needs the request's role, or override: true with approvals.override and a comment (an override completes an approval). Nobody decides for an event they organize (403 self-approval). Reject releases the reservation and allocations; RequestChanges keeps them; Approve closes the request once min_approvals is reached. 409 approval-closed or already-decided.")
            .Produces<DecisionResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapPolicies(IEndpointRouteBuilder app)
    {
        var policies = app.MapV1("/approval-policies").WithTags("Approval policies");

        policies.MapGet("/", async (ApprovalPolicyService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .RequireAuthorization(Permissions.ApprovalPolicies.Manage)
            .WithName("ListApprovalPolicies")
            .WithSummary("Every approval policy, active and inactive, by path and sort order.")
            .Produces<IReadOnlyList<ApprovalPolicyResponse>>();

        policies.MapGet("/{id:guid}", async (Guid id, HttpContext http, ApprovalPolicyService service, CancellationToken ct) =>
            {
                var policy = await service.GetAsync(id, ct);
                EntityTags.Set(http, policy.Version);
                return TypedResults.Ok(policy);
            })
            .RequireAuthorization(Permissions.ApprovalPolicies.Manage)
            .WithName("GetApprovalPolicy")
            .WithSummary("An approval policy. The ETag header is the version for If-Match.")
            .Produces<ApprovalPolicyResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        policies.MapPost("/", async (ApprovalPolicyInput input, HttpContext http, ApprovalPolicyService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCommand(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/approval-policies/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.ApprovalPolicies.Manage)
            .Validate<ApprovalPolicyInput>()
            .WithName("CreateApprovalPolicy")
            .WithSummary("Adds a policy. The condition is {} or {\"all\"|\"any\": [{field, op, value}]} (422 invalid-condition with the path of each error); requiredRole is a role name.")
            .Produces<ApprovalPolicyResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        policies.MapPut("/{id:guid}", async (Guid id, ApprovalPolicyInput input, HttpContext http, ApprovalPolicyService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(id, input.ToCommand(), EntityTags.Optional(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(Permissions.ApprovalPolicies.Manage)
            .Validate<ApprovalPolicyInput>()
            .WithName("UpdateApprovalPolicy")
            .WithSummary("Replaces a policy (deactivate with isActive=false; policies are never deleted). Requests already created keep the role and quorum they copied. If-Match is optional (412 if stale).")
            .Produces<ApprovalPolicyResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }
}
