using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Application.Authorization;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Attendance;

namespace EventFlow.Api.Endpoints;

/// <summary>Phase 10 organizer support: the dashboard, an event's readiness checklist and the attendee CSV export.</summary>
internal static class OrganizerEndpoints
{
    private static readonly string ReadEvent = PermissionPolicies.AnyOf(Permissions.Events.ReadOwn, Permissions.Events.ReadAny);
    private static readonly string ReadAttendees =
        PermissionPolicies.AnyOf(Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny);

    public static IEndpointRouteBuilder MapOrganizerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapV1("/organizer").WithTags("Organizer")
            .MapGet("/dashboard", async (OrganizerDashboardService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(ct)))
            .RequireAuthorization(Permissions.Events.ReadOwn)
            .WithName("GetOrganizerDashboard")
            .WithSummary("The caller's events: counts by status, the next scheduled/published ones, pending actions (holds expiring within 48 h, changes requested, waiting for approval or confirmations, ready to schedule or publish) and registration totals.")
            .Produces<OrganizerDashboardResponse>();

        var events = app.MapV1("/events/{eventId:guid}").WithTags("Organizer");

        events.MapGet("/readiness", async (Guid eventId, EventReadinessService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetAsync(eventId, ct)))
            .RequireAuthorization(ReadEvent)
            .WithName("GetEventReadiness")
            .WithSummary("The checklist before submit, schedule and publish (each item names the commands it blocks) and the actions that apply in the current status, with the reasons a command would refuse. Uses the commands' own checks over a snapshot read without locks. Organizer (events.read_own) or events.read_any; 404 otherwise.")
            .Produces<ReadinessResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        events.MapGet("/attendees/export", async (Guid eventId, AttendeeExportService service, CancellationToken ct) =>
            {
                var export = await service.ExportAsync(eventId, ct);
                return TypedResults.File(export.Content, "text/csv; charset=utf-8", export.FileName);
            })
            .RequireAuthorization(ReadAttendees)
            .RequireRateLimiting(RateLimitPolicies.AttendeeExport)
            .WithTags("Attendees")
            .WithName("ExportAttendees")
            .WithSummary("The event's registrations as CSV: name, ticket type, status, registered at, checked in at (UTC). E-mail addresses only for attendees.read_any. Audited (attendees.exported). 5 a minute per IP (RateLimiting:AttendeeExportsPerMinute).")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }
}
