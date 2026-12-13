using EventFlow.Api.Configuration;
using EventFlow.Api.Endpoints.Contracts;
using EventFlow.Application.Authorization;
using EventFlow.Application.Common;
using EventFlow.Infrastructure.Venues;

namespace EventFlow.Api.Endpoints;

/// <summary>/api/v1/venues and /api/v1/venue-features: venues, features, blocks, availability and search.</summary>
internal static class VenueEndpoints
{
    public static IEndpointRouteBuilder MapVenueEndpoints(this IEndpointRouteBuilder app)
    {
        MapVenues(app);
        MapBlocks(app);
        MapFeatures(app);
        return app;
    }

    private static void MapVenues(IEndpointRouteBuilder app)
    {
        var venues = app.MapV1("/venues").WithTags("Venues");

        venues.MapGet("/", async (string? city, int? minCapacity, string? features, bool? active, Guid? managerId, bool? manageable,
                string? sort, int? page, int? pageSize, VenueService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, VenueService.SortFields, new SortRequest("name", false));
                var filter = new VenueListQuery(QueryParams.Search(city, "city"), MinCapacity(minCapacity),
                    VenueRules.FeatureCodes(features), active, managerId, manageable ?? false);
                return TypedResults.Ok(await service.ListAsync(filter, QueryParams.Page(page, pageSize), order, ct));
            })
            .RequireAuthorization(Permissions.Venues.Read)
            .WithName("ListVenues")
            .WithSummary("Venues. city (case-insensitive), minCapacity, features=CODE,CODE (venues having all of them), active, managerId, manageable=true (only venues the caller may edit); sort=name|city|capacity|createdAt[:asc|desc] (default name).")
            .Produces<PagedResponse<VenueSummary>>()
            .ProducesValidationProblem();

        venues.MapGet("/search", async (string? from, string? to, int? minCapacity, string? features, string? city, string? sort,
                int? page, int? pageSize, VenueAvailabilityService service, CancellationToken ct) =>
            {
                var order = QueryParams.Sort(sort, VenueAvailabilityService.SearchSortFields, new SortRequest("capacity", false));
                var filter = new VenueSearchQuery(RequiredUtc(from, "from"), RequiredUtc(to, "to"), MinCapacity(minCapacity),
                    VenueRules.FeatureCodes(features), QueryParams.Search(city, "city"));
                return TypedResults.Ok(await service.SearchAsync(filter, QueryParams.Page(page, pageSize), order, ct));
            })
            .RequireAuthorization(Permissions.Venues.Read)
            .WithName("SearchVenues")
            .WithSummary("Active venues free for the whole of [from, to) (UTC, at most 31 days): no block and no confirmed reservation or unexpired hold overlaps. minCapacity, features=CODE,CODE (all required), city. Each result has a price estimate. sort=capacity|name|hourlyRate[:asc|desc] (default capacity).")
            .Produces<PagedResponse<VenueSearchResult>>()
            .ProducesValidationProblem();

        venues.MapGet("/{id:guid}/availability", async (Guid id, string? from, string? to, VenueAvailabilityService service,
                CancellationToken ct) =>
                TypedResults.Ok(await service.AvailabilityAsync(id, RequiredUtc(from, "from"), RequiredUtc(to, "to"), ct)))
            .RequireAuthorization(Permissions.Venues.Read)
            .WithName("GetVenueAvailability")
            .WithSummary("Busy intervals (blocks and active reservations) overlapping [from, to), at most 92 days. Only callers who can manage the venue see reasons, events and organizers (detailed=true); others get kind and times only.")
            .Produces<AvailabilityResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();

        venues.MapGet("/{id:guid}", async (Guid id, HttpContext http, VenueService service, CancellationToken ct) =>
            {
                var venue = await service.GetAsync(id, ct);
                EntityTags.Set(http, venue.Version);
                return TypedResults.Ok(venue);
            })
            .RequireAuthorization(Permissions.Venues.Read)
            .WithName("GetVenue")
            .WithSummary("A venue with its address, rates, features and canManage. The ETag header is the version for If-Match.")
            .Produces<VenueResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        venues.MapPost("/", async (VenueInput input, HttpContext http, VenueService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCommand(), ct);
                EntityTags.Set(http, created.Version);
                return TypedResults.Created($"/api/v1/venues/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .Validate<VenueInput>()
            .WithName("CreateVenue")
            .WithSummary("Creates a venue. A venue manager who is not a system administrator becomes its manager; otherwise it starts unassigned. The slug is made from the name and is unique among live venues. Rates must be in the platform currency (422 currency-not-allowed).")
            .Produces<VenueResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        venues.MapPut("/{id:guid}", async (Guid id, VenueInput input, HttpContext http, VenueService service, CancellationToken ct) =>
            {
                var updated = await service.UpdateAsync(id, input.ToCommand(), EntityTags.Required(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .Validate<VenueInput>()
            .WithMetadata(RequiredHeaderMetadata.IfMatch)
            .WithName("UpdateVenue")
            .WithSummary("Replaces a venue's fields and features. Venue managers may edit venues assigned to them or unassigned ones (403 otherwise). Needs If-Match: 428 without, 412 if stale.")
            .Produces<VenueResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);

        venues.MapPut("/{id:guid}/manager", async (Guid id, VenueManagerRequest request, HttpContext http, VenueService service,
                CancellationToken ct) =>
            {
                var updated = await service.AssignManagerAsync(id, request.ManagerId, EntityTags.Optional(http.Request), ct);
                EntityTags.Set(http, updated.Version);
                return TypedResults.Ok(updated);
            })
            .RequireAuthorization(Permissions.Users.Manage)
            .WithName("AssignVenueManager")
            .WithSummary("Assigns the venue's manager (users.manage, i.e. system administrators). The user must hold the VenueManager role (422 not-a-venue-manager); managerId null unassigns. If-Match is optional.")
            .Produces<VenueResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        venues.MapDelete("/{id:guid}", async (Guid id, HttpContext http, VenueService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, EntityTags.Optional(http.Request), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .WithName("DeleteVenue")
            .WithSummary("Soft-deletes a venue (venue-scoped). 409 venue-in-use while a confirmed reservation or an unexpired hold ends in the future. The slug becomes free again.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapBlocks(IEndpointRouteBuilder app)
    {
        var blocks = app.MapV1("/venues/{id:guid}/blocks").WithTags("Venue blocks");

        blocks.MapGet("/", async (Guid id, string? from, string? to, VenueBlockService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListAsync(id, QueryParams.Utc(from, "from"), QueryParams.Utc(to, "to"), ct)))
            .RequireAuthorization(Permissions.Venues.Manage)
            .WithName("ListVenueBlocks")
            .WithSummary("The venue's blocks overlapping [from, to) (default: the next 92 days). Venue-scoped.")
            .Produces<IReadOnlyList<VenueBlockResponse>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();

        blocks.MapPost("/", async (Guid id, VenueBlockInput input, VenueBlockService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(id, input.From, input.To, input.Reason, ct);
                return TypedResults.Created($"/api/v1/venues/{id}/blocks/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .Validate<VenueBlockInput>()
            .WithName("CreateVenueBlock")
            .WithSummary("Blocks [from, to) (venue-scoped). 409 block-overlap (another block), venue-block-conflict (an active reservation; the conflict window is returned).")
            .Produces<VenueBlockResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        blocks.MapDelete("/{blockId:guid}", async (Guid id, Guid blockId, VenueBlockService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, blockId, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .WithName("DeleteVenueBlock")
            .WithSummary("Removes a block (venue-scoped, audited).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static void MapFeatures(IEndpointRouteBuilder app)
    {
        var features = app.MapV1("/venue-features").WithTags("Venue features");

        features.MapGet("/", async (VenueFeatureService service, CancellationToken ct) => TypedResults.Ok(await service.ListAsync(ct)))
            .RequireAuthorization(Permissions.Venues.Read)
            .WithName("ListVenueFeatures")
            .WithSummary("Every venue feature with the number of venues that have it.")
            .Produces<IReadOnlyList<VenueFeatureResponse>>();

        features.MapPost("/", async (VenueFeatureInput input, VenueFeatureService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(input.ToCommand(), ct);
                return TypedResults.Created($"/api/v1/venue-features/{created.Id}", created);
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .Validate<VenueFeatureInput>()
            .WithName("CreateVenueFeature")
            .WithSummary("Adds a feature. The code is upper-case letters, digits and underscores (409 duplicate-code).")
            .Produces<VenueFeatureResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);

        features.MapPut("/{id:guid}", async (Guid id, VenueFeatureInput input, VenueFeatureService service, CancellationToken ct) =>
                TypedResults.Ok(await service.UpdateAsync(id, input.ToCommand(), ct)))
            .RequireAuthorization(Permissions.Venues.Manage)
            .Validate<VenueFeatureInput>()
            .WithName("UpdateVenueFeature")
            .WithSummary("Changes a feature's code or name (409 duplicate-code).")
            .Produces<VenueFeatureResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        features.MapDelete("/{id:guid}", async (Guid id, VenueFeatureService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Permissions.Venues.Manage)
            .WithName("DeleteVenueFeature")
            .WithSummary("Deletes a feature. One that venues still use can only be deleted by a system administrator (409 feature-in-use).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    internal static DateTime RequiredUtc(string? value, string name) =>
        QueryParams.Utc(value, name) ?? throw ProblemException.Validation(name, $"{name} is required (UTC, for example 2027-01-31T10:00:00Z).");

    internal static int? MinCapacity(int? value) =>
        value is < 0 or > VenueRules.MaxCapacity
            ? throw ProblemException.Validation("minCapacity", $"minCapacity must be between 0 and {VenueRules.MaxCapacity}.")
            : value;
}
