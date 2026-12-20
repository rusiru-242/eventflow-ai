using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Attendance;
using EventFlow.Infrastructure.Attendance;
using EventFlow.Infrastructure.Tickets;

namespace EventFlow.Api.Endpoints;

/// <summary>Registrations, the waitlist, the caller's tickets, attendee lists, ticket QR codes and check-in.</summary>
internal static class AttendanceEndpoints
{
    private static readonly string ReadAttendees =
        PermissionPolicies.AnyOf(Permissions.Attendees.ReadOwnEvents, Permissions.Attendees.ReadAny);
    private static readonly string PerformCheckIn =
        PermissionPolicies.AnyOf(Permissions.Checkin.PerformOwnEvents, Permissions.Checkin.PerformAny);

    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events/{eventId:guid}").WithTags("Registrations");

        events.MapPost("/registrations", async (Guid eventId, RegistrationRequest request, RegistrationService service,
                CancellationToken ct) =>
            {
                var registration = await service.RegisterAsync(eventId, request.TicketTypeId, ct);
                return TypedResults.Created($"/api/v1/me/registrations/{registration.Id}", registration);
            })
            .RequireAuthorization(Permissions.Registrations.Create)
            .Validate<RegistrationRequest>()
            .RequireIdempotencyKey<RegistrationRequest>()
            .WithName("RegisterForEvent")
            .WithSummary("Registers the caller for a published event and issues a ticket. Needs Idempotency-Key. 409 already-registered, sold-out (with waitlistAvailable), sales-closed, own-event or registration-closed.")
            .Produces<RegistrationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound);

        events.MapPost("/waitlist", async (Guid eventId, WaitlistRequest request, RegistrationService service, CancellationToken ct) =>
            {
                var entry = await service.JoinWaitlistAsync(eventId, request.TicketTypeId, ct);
                return TypedResults.Created($"/api/v1/me/waitlist/{entry.Id}", entry);
            })
            .RequireAuthorization(Permissions.Registrations.Create)
            .Validate<WaitlistRequest>()
            .RequireIdempotencyKey<WaitlistRequest>()
            .WithName("JoinWaitlist")
            .WithSummary("Joins the waitlist of a sold-out ticket type. Needs Idempotency-Key. 409 waitlist-not-available (seats left), already-waitlisted, already-registered, own-event.")
            .Produces<WaitlistResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound);

        events.MapGet("/attendees", async (Guid eventId, string? q, string? status, int? page, int? pageSize,
                RegistrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.AttendeesAsync(eventId,
                    new AttendeeQuery(QueryParams.Search(q), QueryParams.Enum<RegistrationStatus>(status, "status")),
                    QueryParams.Page(page, pageSize), ct)))
            .RequireAuthorization(ReadAttendees)
            .WithTags("Attendees")
            .WithName("ListAttendees")
            .WithSummary("The event's registrations with name, e-mail, ticket type and check-in time (organizer: attendees.read_own_events; staff: attendees.read_any). q searches name and e-mail.")
            .Produces<PagedResponse<AttendeeResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();

        app.MapV1("/registrations").WithTags("Registrations")
            .MapDelete("/{id:guid}", async (Guid id, RegistrationService service, CancellationToken ct) =>
            {
                await service.CancelAsync(id, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Registrations.ManageOwn)
            .WithName("CancelRegistration")
            .WithSummary("Cancels your registration and ticket until the event starts; the seat goes to the next person on the waitlist. 409 not-cancellable.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapV1("/waitlist").WithTags("Registrations")
            .MapDelete("/{id:guid}", async (Guid id, RegistrationService service, CancellationToken ct) =>
            {
                await service.LeaveWaitlistAsync(id, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Registrations.ManageOwn)
            .WithName("LeaveWaitlist")
            .WithSummary("Leaves the waitlist. 409 not-cancellable if the entry was already promoted.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var me = app.MapV1("/me").WithTags("Me").RequireAuthorization(Permissions.Registrations.ManageOwn);

        me.MapGet("/registrations", async (int? page, int? pageSize, RegistrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MyRegistrationsAsync(QueryParams.Page(page, pageSize), ct)))
            .WithName("ListMyRegistrations")
            .WithSummary("Your registrations, newest first.")
            .Produces<PagedResponse<RegistrationResponse>>();

        me.MapGet("/tickets", async (int? page, int? pageSize, RegistrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MyTicketsAsync(QueryParams.Page(page, pageSize), ct)))
            .WithName("ListMyTickets")
            .WithSummary("Your tickets, newest first. The QR payload comes from GET /tickets/{id}/qr.")
            .Produces<PagedResponse<TicketResponse>>();

        me.MapGet("/tickets/{id:guid}", async (Guid id, RegistrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MyTicketAsync(id, ct)))
            .WithName("GetMyTicket")
            .WithSummary("One of your tickets with its event. Another user's ticket answers 404. The QR payload comes from GET /tickets/{id}/qr.")
            .Produces<TicketResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        me.MapGet("/waitlist", async (int? page, int? pageSize, RegistrationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.MyWaitlistAsync(QueryParams.Page(page, pageSize), ct)))
            .WithName("ListMyWaitlist")
            .WithSummary("Your waitlist entries, newest first (promoted entries keep promotedAt).")
            .Produces<PagedResponse<WaitlistResponse>>();

        app.MapV1("/tickets").WithTags("Tickets")
            .MapGet("/{id:guid}/qr", async (Guid id, HttpContext http, TicketQrService service, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(await service.GetAsync(id, ct));
            })
            .RequireAuthorization(Permissions.Registrations.ManageOwn)
            .WithName("GetTicketQr")
            .WithSummary("The signed QR payload of your ticket; render it as a QR code on the device. 409 ticket-not-valid for cancelled tickets.")
            .Produces<TicketQrResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapV1("/checkins").WithTags("Check-in")
            .MapPost("/scan", async (CheckInRequest request, CheckInService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ScanAsync(request.EventId, request.Payload, request.DeviceInfo, ct)))
            .RequireAuthorization(PerformCheckIn)
            .RequireRateLimiting(RateLimitPolicies.CheckIn)
            .Validate<CheckInRequest>()
            .WithName("ScanTicket")
            .WithSummary("Checks a ticket in at the door (organizer: checkin.perform_own_events; staff: checkin.perform_any). 422 invalid-ticket or wrong-event; 409 ticket-not-valid, check-in-window-closed or duplicate-check-in (with checkedInAt).")
            .Produces<CheckInResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
