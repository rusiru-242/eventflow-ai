using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Common;
using EventFlow.Infrastructure.Events;

namespace EventFlow.Api.Endpoints;

/// <summary>/api/v1/event-categories and /api/v1/events: events, their status transitions, ticket types and the public listing.</summary>
internal static class EventEndpoints
{
    private static readonly string ReadEvent = PermissionPolicies.AnyOf(Permissions.Events.ReadOwn, Permissions.Events.ReadAny);
    private static readonly string UpdateEvent = PermissionPolicies.AnyOf(Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny);
    private static readonly string TransitionEvent = PermissionPolicies.AnyOf(
        Permissions.Events.PublishOwn, Permissions.Events.CancelOwn, Permissions.Events.UpdateAny);

    public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder app)
    {
        MapCategories(app);
        MapPublic(app);
        MapEvents(app);
        MapTicketTypes(app);
        return app;
    }

    private static void MapCategories(IEndpointRouteBuilder app)
    {
        var categories = app.MapV1("/event-categories").WithTags("Event categories");

        categories.MapGet("/", async (bool? includeInactive, HttpContext http, EventCategoryService service, CancellationToken ct) =>
            {
                // Inactive categories are only listed for those who manage them.
                var all = includeInactive == true && http.User.HasClaim(AuthClaims.Permission, Permissions.EventCategories.Manage);
                return TypedResults.Ok(await service.ListAsync(all, ct));
            })
            .AllowAnonymous()
            .WithName("ListEventCategories")
            .WithSummary("Lists the active event categories (anonymous). includeInactive=true also lists inactive ones for event_categories.manage.")
            .Produces<IReadOnlyList<EventCategoryResponse>>();

        categories.MapPost("/", async (EventCategoryInput input, EventCategoryService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/event-categories/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.EventCategories.Manage)
            .Validate<EventCategoryInput>()
            .WithName("CreateEventCategory")
            .WithSummary("Creates a category. The slug defaults to one made from the name. 409 duplicate-name.")
            .Produces<EventCategoryResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        categories.MapPut("/{id:guid}", async (Guid id, EventCategoryInput input, EventCategoryService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UpdateAsync(id, input.ToCommand(), ct)))
            .RequireAuthorization(Permissions.EventCategories.Manage)
            .Validate<EventCategoryInput>()
            .WithName("UpdateEventCategory")
            .WithSummary("Renames or (de)activates a category. Existing events keep an inactive category; new ones cannot use it.")
            .Produces<EventCategoryResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapPublic(IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events/public").WithTags("Public events").AllowAnonymous();

        events.MapGet("/", async (string? q, string? category, string? from, string? to, string? sort, int? page, int? pageSize,
                EventService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, EventService.PublicSortFields, new SortRequest("startsAt", false));
                var filter = new PublicEventQuery(QueryParams.Search(q), QueryParams.Search(category, "category"),
                    QueryParams.Utc(from, "from"), QueryParams.Utc(to, "to"), order.Descending);
                return TypedResults.Ok(await service.ListPublicAsync(filter, QueryParams.Page(page, pageSize), ct));
            })
            .WithName("ListPublicEvents")
            .WithSummary("Published, public events. q searches title and description; category is a category slug; from/to (UTC) keep events overlapping the range. sort=startsAt[:asc|desc].")
            .Produces<PagedResponse<PublicEventSummary>>()
            .ProducesValidationProblem();

        events.MapGet("/{slug}", async (string slug, EventService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetPublicAsync(slug, ct)))
            .WithName("GetPublicEvent")
            .WithSummary("A published event by slug (public or private-by-link) with its ticket types, seats left and sales windows.")
            .Produces<PublicEventResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapEvents(IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events").WithTags("Events");

        events.MapPost("/", async (EventInput input, HttpContext http, EventService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCreate(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/events/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Events.Create)
            .Validate<EventInput>()
            .WithName("CreateEvent")
            .WithSummary("Creates a Draft event owned by the caller. The slug is made from the title and is unique among live events.")
            .Produces<EventResponse>(StatusCodes.Status201Created);

        events.MapGet("/", async (string? q, string? status, string? category, Guid? organizerId, string? from, string? to, string? sort,
                int? page, int? pageSize, EventService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, ["updatedAt", "startsAt", "title"], new SortRequest("updatedAt", true));
                var filter = new EventListQuery(QueryParams.Search(q), QueryParams.Enum<EventStatus>(status, "status"),
                    QueryParams.Search(category, "category"), organizerId, QueryParams.Utc(from, "from"), QueryParams.Utc(to, "to"));
                return TypedResults.Ok(await service.ListAllAsync(filter, QueryParams.Page(page, pageSize), order, ct));
            })
            .RequireAuthorization(Permissions.Events.ReadAny)
            .WithName("ListAllEvents")
            .WithSummary("Every event (events.read_any): q (title), status, category (slug), organizerId, from/to (start, UTC); sort=updatedAt|startsAt|title[:asc|desc].")
            .Produces<PagedResponse<EventAdminSummary>>()
            .ProducesValidationProblem();

        events.MapGet("/mine", async (string? status, string? sort, int? page, int? pageSize, EventService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, EventService.MineSortFields, new SortRequest("updatedAt", true));
                return TypedResults.Ok(await service.ListMineAsync(QueryParams.Page(page, pageSize),
                    QueryParams.Enum<EventStatus>(status, "status"), order, ct));
            })
            .RequireAuthorization(Permissions.Events.ReadOwn)
            .WithName("ListMyEvents")
            .WithSummary("The caller's events. status filters; sort=updatedAt|createdAt|startsAt|title[:asc|desc] (default updatedAt:desc).")
            .Produces<PagedResponse<EventSummary>>()
            .ProducesValidationProblem();

        events.MapGet("/{id:guid}", async (Guid id, HttpContext http, EventService service, CancellationToken ct) =>
            {
                var ev = await service.GetAsync(id, ct);
                EntityTags.Set(http, ev.Version);
                return TypedResults.Ok(ev);
            })
            .RequireAuthorization(ReadEvent)
            .WithName("GetEvent")
            .WithSummary("An event (its organizer, or events.read_any). The ETag header is the version to send in If-Match. 404 for events you cannot see.")
            .Produces<EventResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        events.MapPut("/{id:guid}", async (Guid id, EventInput input, HttpContext http, EventService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(id, input.ToUpdate(), EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(UpdateEvent)
            .Validate<EventInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateEvent")
            .WithSummary("Replaces the editable fields. Draft/ChangesRequested: all; Scheduled/Published: description and visibility; otherwise none (409 not-editable). Needs If-Match: 428 without, 412 if stale.")
            .Produces<EventResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        events.MapDelete("/{id:guid}", async (Guid id, HttpContext http, EventService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, EntityTags.Optional(http.Request), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(UpdateEvent)
            .WithName("DeleteEvent")
            .WithSummary("Soft-deletes a Draft event (409 not-editable otherwise: cancel it instead). If-Match is optional and checked when sent.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        events.MapPost("/{id:guid}/transitions", async (Guid id, TransitionRequest request, HttpContext http, EventService service,
                CancellationToken ct) =>
            {
                var updated = await service.TransitionAsync(id, request.To, request.Reason, EntityTags.Optional(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(TransitionEvent)
            .Validate<TransitionRequest>()
            .WithName("TransitionEvent")
            .WithSummary("Changes the status. Available now: Draft→Cancelled, Scheduled→Published, Scheduled→Cancelled, Published→Cancelled, Published→Completed. Publish/complete need events.publish_own, cancel needs events.cancel_own (own events) or events.update_any. 409 invalid-transition, transition-not-available or transition-guard-failed.")
            .Produces<EventResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);

        events.MapGet("/{id:guid}/history", async (Guid id, EventService service, CancellationToken ct) =>
                TypedResults.Ok(await service.HistoryAsync(id, ct)))
            .RequireAuthorization(ReadEvent)
            .WithName("GetEventHistory")
            .WithSummary("The event's status history, oldest first.")
            .Produces<IReadOnlyList<EventHistoryEntry>>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapTicketTypes(IEndpointRouteBuilder app)
    {
        var ticketTypes = app.MapV1("/events/{eventId:guid}/ticket-types").WithTags("Ticket types");

        ticketTypes.MapGet("/", async (Guid eventId, TicketTypeService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(eventId, ct)))
            .RequireAuthorization(ReadEvent)
            .WithName("ListTicketTypes")
            .Produces<IReadOnlyList<TicketTypeResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        ticketTypes.MapGet("/{id:guid}", async (Guid eventId, Guid id, HttpContext http, TicketTypeService service, CancellationToken ct) =>
            {
                var ticketType = await service.GetAsync(eventId, id, ct);
                EntityTags.Set(http, ticketType.Version);
                return TypedResults.Ok(ticketType);
            })
            .RequireAuthorization(ReadEvent)
            .WithName("GetTicketType")
            .Produces<TicketTypeResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        ticketTypes.MapPost("/", async (Guid eventId, TicketTypeInput input, HttpContext http, TicketTypeService service,
                CancellationToken ct) =>
            {
                var created = await service.CreateAsync(eventId, ToCommand(input), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/events/{eventId}/ticket-types/{created.Id}", created);
            })
            .RequireAuthorization(UpdateEvent)
            .Validate<TicketTypeInput>()
            .WithName("CreateTicketType")
            .WithSummary("Adds a ticket type while the event is Draft, ChangesRequested, Approved or Scheduled. The currency must be the platform currency (422 currency-not-allowed).")
            .Produces<TicketTypeResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        ticketTypes.MapPut("/{id:guid}", async (Guid eventId, Guid id, TicketTypeInput input, HttpContext http,
                TicketTypeService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(eventId, id, ToCommand(input), EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(UpdateEvent)
            .Validate<TicketTypeInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateTicketType")
            .WithSummary("Replaces a ticket type. Once the event is Published only a higher capacity or a later end of sales is accepted. Capacity never drops below sold (409 capacity-below-sold). Needs If-Match.")
            .Produces<TicketTypeResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        ticketTypes.MapDelete("/{id:guid}", async (Guid eventId, Guid id, TicketTypeService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(eventId, id, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(UpdateEvent)
            .WithName("DeleteTicketType")
            .WithSummary("Deletes a ticket type that has no sales, registrations or waitlist entries (409 ticket-type-in-use).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static TicketTypeCommand ToCommand(TicketTypeInput input)
    {
        Money.TryParse(input.Price, out var price); // already validated
        return new TicketTypeCommand(input.Name, price, input.Currency, input.Capacity, input.SalesStartsAt, input.SalesEndsAt);
    }
}
