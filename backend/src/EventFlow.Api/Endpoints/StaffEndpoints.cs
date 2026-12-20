using System.Text;
using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Budgeting;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Admin;
using EventFlow.Infrastructure.Platform;

namespace EventFlow.Api.Endpoints;

/// <summary>Phase 11 staff support: overview, system health, audit logs, settings, the budget list and contact messages.</summary>
internal static class StaffEndpoints
{
    private static readonly string AdminArea = PermissionPolicies.AnyOf([.. AdminOverviewService.AreaPermissions]);
    private static readonly string Health = PermissionPolicies.AnyOf(Permissions.Settings.Manage, Permissions.Ai.Monitor);

    public static IEndpointRouteBuilder MapStaffEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapV1("/admin").WithTags("Admin: overview");
        admin.MapGet("/overview", async (AdminOverviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.OverviewAsync(ct)))
            .RequireAuthorization(AdminArea)
            .WithName("GetAdminOverview")
            .WithSummary("Counts for the staff overview. Any admin-area permission; each section is null without its permission.")
            .Produces<AdminOverviewResponse>();
        admin.MapGet("/system-health", async (AdminOverviewService service, CancellationToken ct) =>
                TypedResults.Ok(await service.HealthAsync(ct)))
            .RequireAuthorization(Health)
            .WithName("GetSystemHealth")
            .WithSummary("Background jobs (last run of this instance), outbox pending and dead letters, database health and version. settings.manage or ai.monitor.")
            .Produces<SystemHealthResponse>();

        MapAudit(app);

        var settings = app.MapV1("/settings").WithTags("Admin: settings").RequireAuthorization(Permissions.Settings.Manage);
        settings.MapGet("/", async (SettingsService service, HttpContext http, CancellationToken ct) =>
            {
                var version = await service.VersionAsync(ct);
                var list = await service.ListAsync(ct);
                EntityTags.Set(http, version.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return TypedResults.Ok(list);
            })
            .WithName("ListSettings")
            .WithSummary("The editable platform settings and the read-only currency, with their types and limits.")
            .Produces<IReadOnlyList<SettingResponse>>();
        settings.MapPut("/", async (UpdateSettingsRequest request, SettingsService service, HttpContext http, CancellationToken ct) =>
            {
                var list = await service.UpdateAsync(request.Changes, EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, (await service.VersionAsync(ct)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                return TypedResults.Ok(list);
            })
            .Validate<UpdateSettingsRequest>()
            .WithName("UpdateSettings")
            .WithSummary("Changes the given settings (others stay). Needs If-Match with the ETag of the last read (428 missing, 412 stale). Unknown, read-only or invalid values are a 400. Audited with before and after.")
            .Produces<IReadOnlyList<SettingResponse>>()
            .ProducesValidationProblem();

        app.MapV1("/budgets").WithTags("Budgets")
            .MapGet("/", async (string? status, bool? overLimit, bool? hasBlockingFailures, string? q, int? page, int? pageSize,
                    BudgetListService service, CancellationToken ct) =>
                {
                    var filter = new BudgetListQuery(QueryParams.Enum<BudgetStatus>(status, "status"), overLimit, hasBlockingFailures,
                        QueryParams.Search(q));
                    return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), ct));
                })
            .RequireAuthorization(Permissions.Budgets.ReadAny)
            .WithName("ListBudgets")
            .WithSummary("Every event's budget with the active rules run now. status, overLimit, hasBlockingFailures, q (event title).")
            .Produces<PagedResponse<BudgetListItem>>()
            .ProducesValidationProblem();

        var contact = app.MapV1("/contact-messages").WithTags("Admin: contact messages")
            .RequireAuthorization(Permissions.ContactMessages.Manage);
        contact.MapGet("/", async (bool? handled, int? page, int? pageSize, ContactService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(handled, QueryParams.Page(page, pageSize), ct)))
            .WithName("ListContactMessages")
            .WithSummary("Messages from the public contact form, newest first. handled=true|false.")
            .Produces<PagedResponse<ContactMessageResponse>>();
        contact.MapPost("/{id:guid}/handle", async (Guid id, HttpContext http, ContactService service, CancellationToken ct) =>
                TypedResults.Ok(await service.HandleAsync(id, http.User.UserId(), ct)))
            .WithName("HandleContactMessage")
            .WithSummary("Marks a message handled (idempotent).")
            .Produces<ContactMessageResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static void MapAudit(IEndpointRouteBuilder app)
    {
        var logs = app.MapV1("/audit-logs").WithTags("Admin: audit logs").RequireAuthorization(Permissions.Audit.Read);
        logs.MapGet("/", async (Guid? actorId, string? actorType, string? action, string? entityType, string? entityId, string? from,
                string? to, string? sort, int? page, int? pageSize, AuditLogService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, ["occurredAt"], new SortRequest("occurredAt", true));
                var filter = Filter(actorId, actorType, action, entityType, entityId, from, to);
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), !order.Descending, ct));
            })
            .WithName("ListAuditLogs")
            .WithSummary("Audit entries, newest first. actorId, actorType, action, entityType, entityId (exact), from/to (UTC), sort=occurredAt[:asc|desc].")
            .Produces<PagedResponse<AuditLogItem>>()
            .ProducesValidationProblem();
        logs.MapGet("/{id:guid}", async (Guid id, AuditLogService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(id, ct)))
            .WithName("GetAuditLog")
            .WithSummary("One audit entry with its changes, IP address and correlation id.")
            .Produces<AuditLogDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        logs.MapGet("/export", async (Guid? actorId, string? actorType, string? action, string? entityType, string? entityId,
                string? from, string? to, HttpContext http, AuditLogService service, CancellationToken ct) =>
            {
                var filter = Filter(actorId, actorType, action, entityType, entityId, from, to);
                await service.BeginExportAsync(filter, ct);
                return Results.Stream(async stream =>
                {
                    await foreach (var line in service.ExportAsync(filter, http.RequestAborted))
                    {
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(line), http.RequestAborted);
                    }
                }, "text/csv; charset=utf-8", "audit-log.csv");
            })
            .RequireRateLimiting(RateLimitPolicies.AuditExport)
            .WithName("ExportAuditLogs")
            .WithSummary("CSV of the matching entries, oldest first, streamed. from and to are required and at most Audit:MaxExportDays (31) apart. Audited (audit.exported). 3 a minute per IP (RateLimiting:AuditExportsPerMinute).")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    private static AuditLogQuery Filter(
        Guid? actorId, string? actorType, string? action, string? entityType, string? entityId, string? from, string? to) =>
        new(actorId, QueryParams.Enum<ActorType>(actorType, "actorType"), QueryParams.Search(action, "action"),
            QueryParams.Search(entityType, "entityType"), QueryParams.Search(entityId, "entityId"), QueryParams.Utc(from, "from"),
            QueryParams.Utc(to, "to"));
}
