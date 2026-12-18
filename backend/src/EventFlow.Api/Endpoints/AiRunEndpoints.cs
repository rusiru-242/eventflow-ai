using EventFlow.Api.Auth;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Ai;
using EventFlow.Infrastructure.Ai;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// AI runs for people, and the endpoints of the AI service (its own token; no user token works there). The service reads
/// only <c>/ai/context</c> and writes only progress and proposals.
/// </summary>
internal static class AiRunEndpoints
{
    private static readonly string ReadRuns =
        PermissionPolicies.AnyOf(Permissions.Proposals.ReadOwn, Permissions.Proposals.ReadAny, Permissions.Ai.Monitor);

    private static readonly string ManageRuns = PermissionPolicies.AnyOf(Permissions.Planning.SubmitOwn, Permissions.Ai.Monitor);

    public static IEndpointRouteBuilder MapAiRunEndpoints(this IEndpointRouteBuilder app)
    {
        MapHumanEndpoints(app);
        MapServiceEndpoints(app);
        return app;
    }

    private static void MapHumanEndpoints(IEndpointRouteBuilder app)
    {
        var runs = app.MapV1("/ai/runs").WithTags("AI runs");

        runs.MapGet("/", async (string? status, Guid? eventId, string? kind, int? page, int? pageSize, string? sort, AiRunService service,
                CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, AiRunService.SortFields, new SortRequest("createdAt", true));
                return TypedResults.Ok(await service.ListAsync(QueryParams.Enum<AiWorkflowStatus>(status, "status"), eventId,
                    QueryParams.Page(page, pageSize), order, ct, kind));
            })
            .RequireAuthorization(ReadRuns)
            .WithName("ListAiRuns")
            .WithSummary("AI planning runs, newest first: your own events', or all with ai.monitor or proposals.read_any.")
            .Produces<PagedResponse<AiRunSummary>>();

        runs.MapGet("/{id:guid}", async (Guid id, AiRunService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .RequireAuthorization(ReadRuns)
            .WithName("GetAiRun")
            .WithSummary("A run with its progress, steps and proposals.")
            .Produces<AiRunDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        runs.MapPost("/{id:guid}/cancel", async (Guid id, AiRunService service, CancellationToken ct) =>
                TypedResults.Ok(await service.CancelAsync(id, ct)))
            .RequireAuthorization(ManageRuns)
            .WithName("CancelAiRun")
            .WithSummary("Cancels a queued or running run (your own events', or any with ai.monitor).")
            .Produces<AiRunDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        runs.MapPost("/{id:guid}/retry", async (Guid id, AiRunService service, CancellationToken ct) =>
                TypedResults.Ok(await service.RetryAsync(id, ct)))
            .RequireAuthorization(ManageRuns)
            .WithName("RetryAiRun")
            .WithSummary("Queues a failed run again (your own events', or any with ai.monitor).")
            .Produces<AiRunDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented);
    }

    private static void MapServiceEndpoints(IEndpointRouteBuilder app)
    {
        var context = app.MapV1("/ai/context").WithTags("AI service");

        context.MapGet("/events/{eventId:guid}", async (Guid eventId, AiContextService service, CancellationToken ct) =>
                TypedResults.Ok(await service.EventAsync(eventId, ct)))
            .RequireAuthorization(ServiceAuthentication.ReadContext)
            .WithName("GetAiEventContext")
            .WithSummary("Service only. What planning needs about an event with an active run; no personal data.")
            .Produces<AiEventContext>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        context.MapGet("/venues", async (string? from, string? to, int? minCapacity, string[]? feature, AiContextService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.VenuesAsync(Required(from, "from"), Required(to, "to"), minCapacity, feature ?? [], ct)))
            .RequireAuthorization(ServiceAuthentication.ReadContext)
            .WithName("SearchAiVenueContext")
            .WithSummary("Service only. Venues free for the window, smallest first, with price estimates.")
            .Produces<IReadOnlyList<AiVenueContext>>();

        context.MapGet("/equipment", async (string? from, string? to, AiContextService service, CancellationToken ct) =>
                TypedResults.Ok(await service.EquipmentAsync(Required(from, "from"), Required(to, "to"), ct)))
            .RequireAuthorization(ServiceAuthentication.ReadContext)
            .WithName("GetAiEquipmentContext")
            .WithSummary("Service only. Equipment with the quantity available in the window.")
            .Produces<IReadOnlyList<AiEquipmentContext>>();

        context.MapGet("/budget-rules", async (AiContextService service, CancellationToken ct) =>
                TypedResults.Ok(await service.BudgetRulesAsync(ct)))
            .RequireAuthorization(ServiceAuthentication.ReadContext)
            .WithName("GetAiBudgetRuleContext")
            .WithSummary("Service only. The active budget rules.")
            .Produces<IReadOnlyList<AiBudgetRuleContext>>();

        app.MapV1("/ai/runs/{id:guid}/progress").WithTags("AI service")
            .MapPost("/", async (Guid id, AiProgressInput input, AiCallbackService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ProgressAsync(id, input, ct)))
            .RequireAuthorization(ServiceAuthentication.SubmitProposal)
            .WithName("ReportAiRunProgress")
            .WithSummary("Service only. Progress of the current dispatch; 409 run-not-active means stop.")
            .Produces<AiProgressResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapV1("/ai/proposals").WithTags("AI service")
            .MapPost("/", async (ProposalSubmissionInput input, AiCallbackService service, CancellationToken ct) =>
                TypedResults.Ok(await service.SubmitAsync(input, ct)))
            .RequireAuthorization(ServiceAuthentication.SubmitProposal)
            .WithName("SubmitAiProposal")
            .WithSummary("Service only. Stores an immutable proposal (schema 1.0) and hands the run to human review.")
            .Produces<ProposalSubmissionResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static DateTime Required(string? value, string name) =>
        QueryParams.Utc(value, name) ?? throw ProblemException.Validation(name, $"{name} is required.");
}
