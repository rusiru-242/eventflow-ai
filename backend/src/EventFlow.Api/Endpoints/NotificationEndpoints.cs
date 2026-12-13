using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Approvals;
using EventFlow.Infrastructure.Attendance;
using EventFlow.Infrastructure.Notifications;
using EventFlow.Infrastructure.Platform;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// Phase 09: in-app notifications and preferences (any signed-in user, own data only), the attendee dashboard, the
/// public contact form and the organizer's list of approval requests for an event.
/// </summary>
internal static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var notifications = app.MapV1("/notifications").WithTags("Notifications");

        notifications.MapGet("/", async (bool? unread, int? page, int? pageSize, NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(unread == true, QueryParams.Page(page, pageSize), ct)))
            .WithName("ListNotifications")
            .WithSummary("The caller's notifications, newest first; unread=true for unread ones only.")
            .Produces<PagedResponse<NotificationResponse>>()
            .ProducesValidationProblem();

        notifications.MapGet("/unread-count", async (NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(new UnreadCountResponse(await service.UnreadCountAsync(ct))))
            .WithName("GetUnreadNotificationCount")
            .WithSummary("How many of the caller's notifications are unread.")
            .Produces<UnreadCountResponse>();

        notifications.MapPost("/{id:guid}/read", async (Guid id, NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MarkReadAsync(id, ct)))
            .WithName("MarkNotificationRead")
            .WithSummary("Marks one of the caller's notifications read (idempotent). Another user's notification answers 404.")
            .Produces<NotificationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        notifications.MapPost("/read-all", async (NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MarkAllReadAsync(ct)))
            .WithName("MarkAllNotificationsRead")
            .WithSummary("Marks every unread notification of the caller read.")
            .Produces<MarkAllReadResponse>();

        var me = app.MapV1("/me").WithTags("Me");

        me.MapGet("/notification-preferences", async (NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.PreferencesAsync(ct)))
            .WithName("GetNotificationPreferences")
            .WithSummary("Every channel × notification type with its effective setting (isDefault when no preference overrides it).")
            .Produces<NotificationPreferencesResponse>();

        me.MapPut("/notification-preferences", async (NotificationPreferencesInput input, NotificationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UpdatePreferencesAsync(input.ToChanges(), ct)))
            .Validate<NotificationPreferencesInput>()
            .WithName("UpdateNotificationPreferences")
            .WithSummary("Sets the given channel × type preferences (type * = every type of the channel); the others stay. Channels: InApp, Email.")
            .Produces<NotificationPreferencesResponse>()
            .ProducesValidationProblem();

        me.MapGet("/dashboard", async (RegistrationService service, CancellationToken ct) => TypedResults.Ok(await service.DashboardAsync(ct)))
            .WithName("GetMyDashboard")
            .WithSummary("The attendee dashboard in one call: upcoming registrations (next five), valid tickets, waitlist entries, unread and recent notifications.")
            .Produces<DashboardResponse>();

        app.MapV1("/contact").WithTags("Contact")
            .MapPost("/", async (ContactInput input, ContactService service, CancellationToken ct) =>
            {
                await service.SubmitAsync(input.ToCommand(), ct);
                return TypedResults.Accepted((string?)null, new ContactReceivedResponse("received"));
            })
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Contact)
            .Validate<ContactInput>()
            .WithName("SubmitContactMessage")
            .WithSummary("Anonymous contact form (3 a minute per IP). Stores the message for staff; no e-mail is sent. Leave website empty.")
            .Produces<ContactReceivedResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapV1("/events/{eventId:guid}/approvals").WithTags("Approvals")
            .MapGet("/", async (Guid eventId, ApprovalService service, CancellationToken ct) => TypedResults.Ok(await service.ForEventAsync(eventId, ct)))
            .RequireAuthorization(PermissionPolicies.AnyOf(Permissions.Events.ReadOwn, Permissions.Events.ReadAny))
            .WithName("ListEventApprovals")
            .WithSummary("The event's approval requests, newest first, with their decisions: its organizer (events.read_own) or events.read_any.")
            .Produces<IReadOnlyList<EventApprovalResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
