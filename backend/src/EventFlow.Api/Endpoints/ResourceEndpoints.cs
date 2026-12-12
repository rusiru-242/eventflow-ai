using EventFlow.Api.Auth;
using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Resources;

namespace EventFlow.Api.Endpoints;

/// <summary>
/// Equipment and resources: the catalogue (/equipment-categories, /equipment, /equipment-units), availability,
/// allocations (/events/{eventId}/allocations, /allocations), movements and the shortage report.
/// </summary>
internal static class ResourceEndpoints
{
    private static readonly string UpdateEvent = PermissionPolicies.AnyOf(Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny);
    private static readonly string ReadEventAllocations = PermissionPolicies.AnyOf(
        Permissions.Events.ReadOwn, Permissions.Events.ReadAny, Permissions.Allocations.ReadAny);
    private static readonly string ReleaseAllocation = PermissionPolicies.AnyOf(
        Permissions.Events.UpdateOwn, Permissions.Events.UpdateAny, Permissions.Allocations.Confirm);
    private static readonly string ReadMovements = PermissionPolicies.AnyOf(Permissions.Movements.Record, Permissions.Allocations.ReadAny);

    public static IEndpointRouteBuilder MapResourceEndpoints(this IEndpointRouteBuilder app)
    {
        MapCategories(app);
        MapEquipment(app);
        MapUnits(app);
        MapAllocations(app);
        return app;
    }

    private static void MapCategories(IEndpointRouteBuilder app)
    {
        var categories = app.MapV1("/equipment-categories").WithTags("Equipment");

        categories.MapGet("/", async (EquipmentCategoryService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("ListEquipmentCategories")
            .WithSummary("Every equipment category with the number of items in it.")
            .Produces<IReadOnlyList<EquipmentCategoryResponse>>();

        categories.MapPost("/", async (EquipmentCategoryInput input, EquipmentCategoryService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.Name, ct);
                return TypedResults.Created($"/api/v1/equipment-categories/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentCategoryInput>()
            .WithName("CreateEquipmentCategory")
            .WithSummary("Adds a category (409 duplicate-name).")
            .Produces<EquipmentCategoryResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        categories.MapPut("/{id:guid}", async (Guid id, EquipmentCategoryInput input, EquipmentCategoryService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UpdateAsync(id, input.Name, ct)))
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentCategoryInput>()
            .WithName("UpdateEquipmentCategory")
            .WithSummary("Renames a category (409 duplicate-name).")
            .Produces<EquipmentCategoryResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        categories.MapDelete("/{id:guid}", async (Guid id, EquipmentCategoryService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .WithName("DeleteEquipmentCategory")
            .WithSummary("Deletes an unused category (409 category-in-use while any item, deleted ones included, refers to it).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapEquipment(IEndpointRouteBuilder app)
    {
        var equipment = app.MapV1("/equipment").WithTags("Equipment");

        equipment.MapGet("/", async (Guid? category, string? q, bool? active, bool? serialized, string? sort, int? page, int? pageSize,
                EquipmentService service, CancellationToken ct) =>
            {
                var filter = new EquipmentListQuery(category, QueryParams.Search(q), active, serialized);
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize),
                    QueryParams.Sort(sort, EquipmentService.SortFields, new SortRequest("name", false)), ct));
            })
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("ListEquipment")
            .WithSummary("Equipment items. category (id), q (name or SKU), active, serialized; sort=name|sku|createdAt|totalQuantity|dailyRate[:asc|desc] (default name). capacity is what can be allocated.")
            .Produces<PagedResponse<EquipmentSummary>>()
            .ProducesValidationProblem();

        equipment.MapGet("/availability", async (string? from, string? to, string? items, EquipmentAvailabilityService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.CheckAsync(Required(QueryParams.Utc(from, "from"), "from"), Required(QueryParams.Utc(to, "to"), "to"),
                    ResourceRules.Items(items), ct)))
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("CheckEquipmentAvailability")
            .WithSummary("Checks several items for [from, to) (UTC, at most 92 days): items=EQUIPMENT_ID:QUANTITY,… (up to 50). For each: capacity, exact peak demand, available and fits; fits is true when every item fits.")
            .Produces<BatchAvailabilityResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        equipment.MapGet("/{id:guid}", async (Guid id, HttpContext http, EquipmentService service, CancellationToken ct) =>
            {
                var item = await service.GetAsync(id, ct);
                EntityTags.Set(http, item.Version);
                return TypedResults.Ok(item);
            })
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("GetEquipment")
            .WithSummary("An equipment item with its capacity and, if serialized, its units by status. The ETag header is the version for If-Match.")
            .Produces<EquipmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        equipment.MapGet("/{id:guid}/availability", async (Guid id, string? from, string? to, int? qty, EquipmentAvailabilityService service,
                CancellationToken ct) =>
            {
                var requested = qty ?? 1;
                if (requested is < 1 or > ResourceRules.MaxQuantity)
                {
                    throw ProblemException.Validation("qty", "qty must be at least 1.");
                }

                return TypedResults.Ok(await service.GetAsync(id, Required(QueryParams.Utc(from, "from"), "from"),
                    Required(QueryParams.Utc(to, "to"), "to"), requested, ct));
            })
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("GetEquipmentAvailability")
            .WithSummary("Capacity, exact peak demand, available and whether qty (default 1) fits in [from, to) (UTC, at most 92 days), with the demand profile and the allocations using the item (allocation and event details only with allocations.read_any).")
            .Produces<EquipmentAvailabilityResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        equipment.MapPost("/", async (EquipmentInput input, HttpContext http, EquipmentService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCommand(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/equipment/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentInput>()
            .WithName("CreateEquipment")
            .WithSummary("Creates an item. Without a SKU one is generated; SKUs are unique among live items (409 duplicate-sku). The daily rate is in the platform currency (422 currency-not-allowed). initialQuantity: starting stock of a non-serialized item.")
            .Produces<EquipmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        equipment.MapPut("/{id:guid}", async (Guid id, EquipmentInput input, HttpContext http, EquipmentService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(id, input.ToCommand(), EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateEquipment")
            .WithSummary("Replaces an item's fields (not its stock, and isSerialized cannot change: 422). Needs If-Match: 428 without, 412 if stale.")
            .Produces<EquipmentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        equipment.MapDelete("/{id:guid}", async (Guid id, HttpContext http, EquipmentService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, EntityTags.Optional(http.Request), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .WithName("DeleteEquipment")
            .WithSummary("Soft-deletes an item. 409 equipment-in-use while a confirmed allocation or an unexpired hold ends in the future. The SKU becomes free again.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        equipment.MapPost("/{id:guid}/stock-adjustments", async (Guid id, StockAdjustmentRequest request, EquipmentService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.AdjustStockAsync(id, request.Delta, request.Reason, ct)))
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<StockAdjustmentRequest>()
            .WithName("AdjustEquipmentStock")
            .WithSummary("Adds delta (negative removes) to a non-serialized item's stock under its row lock; audited. 409 stock-below-zero; 422 equipment-serialized. A reduction that leaves allocations short is allowed and the future shortage segments come back in warnings.")
            .Produces<StockAdjustmentResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static void MapUnits(IEndpointRouteBuilder app)
    {
        var units = app.MapV1("/equipment/{id:guid}/units").WithTags("Equipment");

        units.MapGet("/", async (Guid id, EquipmentUnitService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(id, ct)))
            .RequireAuthorization(Permissions.Equipment.Read)
            .WithName("ListEquipmentUnits")
            .WithSummary("The units of an item, by serial number.")
            .Produces<IReadOnlyList<EquipmentUnitResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        units.MapPost("/", async (Guid id, EquipmentUnitInput input, EquipmentUnitService service, CancellationToken ct) =>
            {
                var created = await service.AddAsync(id, input.SerialNumber, input.Status, ct);
                return TypedResults.Created($"/api/v1/equipment-units/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentUnitInput>()
            .WithName("AddEquipmentUnit")
            .WithSummary("Adds a unit to a serialized item (422 equipment-not-serialized); serial numbers are unique per item (409 duplicate-serial-number). totalQuantity is recomputed.")
            .Produces<EquipmentUnitResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapV1("/equipment-units").WithTags("Equipment")
            .MapPut("/{id:guid}", async (Guid id, EquipmentUnitUpdate input, HttpContext http, EquipmentUnitService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UpdateAsync(id, input.SerialNumber, input.Status, EntityTags.Optional(http.Request), ct)))
            .RequireAuthorization(Permissions.Equipment.Manage)
            .Validate<EquipmentUnitUpdate>()
            .WithName("UpdateEquipmentUnit")
            .WithSummary("Changes a unit's serial number or status by hand: Available ↔ Maintenance, or → Retired (final). InUse is set only by movements (409 invalid-unit-status). totalQuantity is recomputed. If-Match is optional.")
            .Produces<EquipmentUnitResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
    }

    private static void MapAllocations(IEndpointRouteBuilder app)
    {
        var events = app.MapV1("/events/{eventId:guid}/allocations").WithTags("Equipment allocations");

        events.MapPost("/", async (Guid eventId, AllocationRequest request, AllocationService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(eventId, request.ToCommands(), request.From, request.To, ct);
                return TypedResults.Created($"/api/v1/events/{eventId}/allocations", created);
            })
            .RequireAuthorization(UpdateEvent)
            .Validate<AllocationRequest>()
            .RequireIdempotencyKey<AllocationRequest>()
            .WithName("AllocateEquipment")
            .WithSummary("Holds every item for [from, to) until Resources:HoldDuration (72 h), all or nothing. Needs Idempotency-Key. The event must be Draft, ChangesRequested, UnderReview or Approved (409 event-not-reservable); the window must cover its dates (422 window-does-not-cover-event) and lie within its active venue reservation (422 window-outside-reservation). 409 insufficient-stock lists requested, capacity, peak and available per item; 409 equipment-inactive.")
            .Produces<AllocationSetResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        events.MapGet("/", async (Guid eventId, AllocationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListForEventAsync(eventId, ct)))
            .RequireAuthorization(ReadEventAllocations)
            .WithName("ListEventAllocations")
            .WithSummary("The event's allocations with cost estimates, newest first (its organizer, events.read_any or allocations.read_any).")
            .Produces<IReadOnlyList<AllocationResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        var allocations = app.MapV1("/allocations").WithTags("Equipment allocations");

        allocations.MapGet("/", async (Guid? equipmentId, string? from, string? to, string? status, int? page, int? pageSize,
                AllocationService service, CancellationToken ct) =>
            {
                var filter = new AllocationListQuery(equipmentId, QueryParams.Utc(from, "from"), QueryParams.Utc(to, "to"),
                    QueryParams.Enum<BookingStatus>(status, "status"));
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), ct));
            })
            .RequireAuthorization(Permissions.Allocations.ReadAny)
            .WithName("ListAllocations")
            .WithSummary("The allocations calendar with event title, organizer and item, ordered by time. equipmentId, from/to (UTC, both or neither, at most 92 days; overlapping), status.")
            .Produces<PagedResponse<AllocationCalendarItem>>()
            .ProducesValidationProblem();

        allocations.MapPost("/{id:guid}/confirm", async (Guid id, AllocationService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ConfirmAsync(id, ct)))
            .RequireAuthorization(Permissions.Allocations.Confirm)
            .WithName("ConfirmAllocation")
            .WithSummary("Held → Confirmed while the hold has not expired. 409 hold-expired or invalid-state.")
            .Produces<AllocationResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        allocations.MapPost("/{id:guid}/release", async (Guid id, ReleaseAllocationRequest? request, AllocationService service,
                CancellationToken ct) =>
            {
                if (request?.Reason is { Length: > ResourceRules.MaxReason })
                {
                    throw ProblemException.Validation("reason", $"reason must be at most {ResourceRules.MaxReason} characters.");
                }

                return TypedResults.Ok(await service.ReleaseAsync(id, request?.Reason, ct));
            })
            .RequireAuthorization(ReleaseAllocation)
            .WithName("ReleaseAllocation")
            .WithSummary("Held/Confirmed → Released with an optional reason (the event's organizer, events.update_any or allocations.confirm). 409 invalid-state, equipment-outstanding (units still checked out).")
            .Produces<AllocationResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        allocations.MapPost("/{id:guid}/extend-hold", async (Guid id, ExtendHoldRequest request, AllocationService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.ExtendHoldAsync(id, request.HoldExpiresAt, ct)))
            .RequireAuthorization(Permissions.Allocations.Confirm)
            .Validate<ExtendHoldRequest>()
            .WithName("ExtendAllocationHold")
            .WithSummary("Moves an unexpired hold's expiry later, up to Resources:MaxHoldDuration (14 days) after the hold was created (422 hold-extension-limit). 409 hold-expired or invalid-state.")
            .Produces<AllocationResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        allocations.MapPost("/{id:guid}/movements", async (Guid id, MovementRequest request, MovementService service, CancellationToken ct) =>
            {
                var recorded = await service.RecordAsync(id, request.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/allocations/{id}/movements", recorded);
            })
            .RequireAuthorization(Permissions.Movements.Record)
            .Validate<MovementRequest>()
            .WithName("RecordMovement")
            .WithSummary("Records CheckOut (confirmed allocations only), Return, Damaged or Lost. Serialized items: equipmentUnitId and quantity 1; the unit goes Available → InUse → Available, Maintenance (damaged) or Retired (lost). Outstanding units stay between 0 and the allocated quantity (409 movement-exceeds-allocation); 409 unit-not-available, unit-not-checked-out, invalid-state.")
            .Produces<RecordedMovementResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        allocations.MapGet("/{id:guid}/movements", async (Guid id, MovementService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(id, ct)))
            .RequireAuthorization(ReadMovements)
            .WithName("ListMovements")
            .WithSummary("The allocation's movement ledger in time order, with a summary: allocated, checked out, returned, damaged, lost and outstanding.")
            .Produces<MovementListResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapV1("/resources").WithTags("Equipment allocations")
            .MapGet("/shortages", async (string? from, string? to, ShortageService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ReportAsync(Required(QueryParams.Utc(from, "from"), "from"), Required(QueryParams.Utc(to, "to"), "to"), ct)))
            .RequireAuthorization(Permissions.Allocations.ReadAny)
            .WithName("GetShortages")
            .WithSummary("Per item, the segments of [from, to) (UTC, at most 92 days) where the peak of confirmed and unexpired held allocations exceeds current capacity, with capacity, demand, shortfall and the allocations and events involved.")
            .Produces<ShortageReport>()
            .ProducesValidationProblem();
    }

    private static DateTime Required(DateTime? value, string name) =>
        value ?? throw ProblemException.Validation(name, $"{name} is required (UTC, e.g. 2027-03-01T09:00:00Z).");
}
