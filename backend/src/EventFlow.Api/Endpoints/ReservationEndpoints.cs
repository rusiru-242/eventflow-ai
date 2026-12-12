using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Api.Endpoints;

/// <summary>Venue reservations: holds by organizers, confirmation and release by venue managers, the managers' calendar.</summary>
internal static class ReservationEndpoints
{
    private static readonly string UpdateEvent = PermissionPolicies.AnyOf(Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny);
    private static readonly string ReadEventReservations = PermissionPolicies.AnyOf(
        Permissions.Events.ReadOwn, Permissions.Events.ReadAny, Permissions.Reservations.ReadAny);
    private static readonly string ReleaseReservation = PermissionPolicies.AnyOf(
        Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny, Permissions.Reservations.Confirm);

    public static IEndpointRouteBuilder MapReservationEndpoints(this IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events/{eventId:guid}/reservations").WithTags("Venue reservations");

        events.MapPost("/", async (Guid eventId, ReservationRequest request, ReservationService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(eventId, request.VenueId, request.From, request.To, ct);
                return TypedResults.Created($"/api/v1/events/{eventId}/reservations", created);
            })
            .RequireAuthorization(UpdateEvent)
            .Validate<ReservationRequest>()
            .RequireIdempotencyKey<ReservationRequest>()
            .WithName("HoldVenue")
            .WithSummary("Holds a venue for the event (Draft, ChangesRequested, UnderReview or Approved) until Venues:HoldDuration (72 h). Needs Idempotency-Key. The window must cover the event's dates (422 window-does-not-cover-event). 409 venue-conflict or venue-blocked (with the conflicting window), capacity-too-small, venue-inactive, reservation-exists, event-not-reservable.")
            .Produces<ReservationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        events.MapGet("/", async (Guid eventId, ReservationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListForEventAsync(eventId, ct)))
            .RequireAuthorization(ReadEventReservations)
            .WithName("ListEventReservations")
            .WithSummary("The event's reservations, newest first (its organizer, events.read_any, or reservations.read_any; venue managers see those at their venues).")
            .Produces<IReadOnlyList<ReservationResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        var reservations = app.MapV1("/reservations").WithTags("Venue reservations");

        reservations.MapGet("/", async (Guid? venueId, string? from, string? to, string? status, int? page, int? pageSize,
                ReservationService service, CancellationToken ct) =>
            {
                var filter = new ReservationListQuery(venueId, QueryParams.Utc(from, "from"), QueryParams.Utc(to, "to"),
                    QueryParams.Enum<BookingStatus>(status, "status"));
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), ct));
            })
            .RequireAuthorization(Permissions.Reservations.ReadAny)
            .WithName("ListReservations")
            .WithSummary("The reservations calendar with event title and organizer, ordered by time. venueId, from/to (UTC, both or neither, at most 92 days; overlapping), status. Venue managers see only venues they can manage.")
            .Produces<PagedResponse<ReservationCalendarItem>>()
            .ProducesValidationProblem();

        reservations.MapPost("/{id:guid}/confirm", async (Guid id, ReservationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ConfirmAsync(id, ct)))
            .RequireAuthorization(Permissions.Reservations.Confirm)
            .WithName("ConfirmReservation")
            .WithSummary("Held → Confirmed while the hold has not expired (venue-scoped). 409 hold-expired or invalid-state.")
            .Produces<ReservationResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        reservations.MapPost("/{id:guid}/release", async (Guid id, ReleaseReservationRequest? request, ReservationService service,
                CancellationToken ct) =>
            {
                if (request?.Reason is { Length: > EventRules.MaxReason })
                {
                    throw ProblemException.Validation("reason", $"reason must be at most {EventRules.MaxReason} characters.");
                }

                return TypedResults.Ok(await service.ReleaseAsync(id, request?.Reason, ct));
            })
            .RequireAuthorization(ReleaseReservation)
            .ProducesValidationProblem()
            .WithName("ReleaseReservation")
            .WithSummary("Held/Confirmed → Released, with an optional reason (the event's organizer, events.update_any, or a manager of the venue). 409 invalid-state.")
            .Produces<ReservationResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        reservations.MapPost("/{id:guid}/extend-hold", async (Guid id, ExtendHoldRequest request, ReservationService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.ExtendHoldAsync(id, request.HoldExpiresAt, ct)))
            .RequireAuthorization(Permissions.Reservations.Confirm)
            .Validate<ExtendHoldRequest>()
            .WithName("ExtendReservationHold")
            .WithSummary("Moves an unexpired hold's expiry later, up to Venues:MaxHoldDuration after the hold was created (422 hold-extension-limit). Venue-scoped. 409 hold-expired or invalid-state.")
            .Produces<ReservationResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
