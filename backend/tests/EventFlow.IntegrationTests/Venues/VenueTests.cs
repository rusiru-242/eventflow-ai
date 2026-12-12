using System.Net;
using EventFlow.Application.Common;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>§7 tests 1 and 11: venue CRUD with manager scoping, manager assignment, features, soft delete and slugs.</summary>
public class VenueTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly VenueKit kit = new(fixture);

    [Fact]
    public async Task A_venue_manager_cannot_edit_delete_or_block_a_venue_managed_by_someone_else()
    {
        var (managerA, _) = await kit.NewVenueManagerAsync();
        var (_, managerBId) = await kit.NewVenueManagerAsync();
        var venue = await kit.CreateVenueAsync(managerId: managerBId);
        var id = venue["id"]!.GetValue<Guid>();
        var etag = $"\"{venue["version"]!.GetValue<string>()}\"";

        var edit = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{id}", VenueKit.VenueBody(), managerA, etag);
        await EventKit.ShouldBeProblemAsync(edit, HttpStatusCode.Forbidden, ProblemTypes.Forbidden);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{id}", null, managerA))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await kit.BlockAsync(id, VenueKit.Slot(5), VenueKit.Slot(5, 4), managerA)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/{id}/blocks", managerA)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Reading is fine (venues.read), and the response says the caller cannot manage it.
        var read = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/{id}", managerA));
        read["canManage"]!.GetValue<bool>().Should().BeFalse();
    }

    [Fact]
    public async Task A_venue_manager_owns_the_venues_they_create_and_manages_unassigned_ones()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/venues", VenueKit.VenueBody(name: "Managers Hall"), manager);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var venue = await EventKit.JsonAsync(created);
        venue["managerId"]!.GetValue<Guid>().Should().Be(managerId, "a venue manager owns the venues they create");
        venue["canManage"]!.GetValue<bool>().Should().BeTrue();
        venue["slug"]!.GetValue<string>().Should().StartWith("managers-hall");
        venue["hourlyRate"]!.GetValue<string>().Should().Be("1000.00");
        venue["currency"]!.GetValue<string>().Should().Be("LKR");
        created.Headers.ETag!.Tag.Should().Be($"\"{venue["version"]!.GetValue<string>()}\"");

        var id = venue["id"]!.GetValue<Guid>();
        var features = await kit.FeatureIdsAsync();
        var body = VenueKit.VenueBody(name: "Managers Hall", capacity: 250, dailyRate: "7000.50", features: [features["WIFI"], features["STAGE"]]);
        var updated = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{id}", body, manager, created.Headers.ETag.Tag);
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        var json = await EventKit.JsonAsync(updated);
        json["capacity"]!.GetValue<int>().Should().Be(250);
        json["dailyRate"]!.GetValue<string>().Should().Be("7000.50");
        json["features"]!.AsArray().Select(f => f!["code"]!.GetValue<string>()).Should().BeEquivalentTo(["STAGE", "WIFI"]);

        // The old ETag is stale now; no If-Match is 428.
        await EventKit.ShouldBeProblemAsync(
            await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{id}", body, manager, created.Headers.ETag.Tag),
            HttpStatusCode.PreconditionFailed, ProblemTypes.PreconditionFailed);
        await EventKit.ShouldBeProblemAsync(
            await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{id}", body, manager, null),
            (HttpStatusCode)428, ProblemTypes.PreconditionRequired);

        (await kit.BlockAsync(id, VenueKit.Slot(3), VenueKit.Slot(3, 2), manager)).StatusCode.Should().Be(HttpStatusCode.Created);

        // An administrator's venue starts unassigned, and every venue manager may manage it until one is assigned.
        var unassigned = await kit.CreateVenueAsync();
        unassigned["managerId"].Should().BeNull();
        var unassignedId = unassigned["id"]!.GetValue<Guid>();
        (await kit.BlockAsync(unassignedId, VenueKit.Slot(3), VenueKit.Slot(3, 2), manager)).StatusCode.Should().Be(HttpStatusCode.Created);
        var (other, _) = await kit.NewVenueManagerAsync();
        (await kit.BlockAsync(id, VenueKit.Slot(4), VenueKit.Slot(4, 2), other)).StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "the venue belongs to the manager who created it");
    }

    [Fact]
    public async Task The_admin_manages_every_venue_and_only_venue_managers_can_be_assigned()
    {
        var (_, managerId) = await kit.NewVenueManagerAsync();
        var venue = await kit.CreateVenueAsync(managerId: managerId);
        var id = venue["id"]!.GetValue<Guid>();
        venue["managerId"]!.GetValue<Guid>().Should().Be(managerId);

        var admin = await kit.AdminAsync();
        var edit = await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{id}", VenueKit.VenueBody(capacity: 300), admin,
            $"\"{venue["version"]!.GetValue<string>()}\"");
        edit.StatusCode.Should().Be(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync());

        var organizerId = (await kit.Events.NewOrganizerAsync()).Id;
        await EventKit.ShouldBeProblemAsync(await kit.AssignManagerAsync(id, organizerId), HttpStatusCode.UnprocessableEntity,
            ProblemTypes.NotAVenueManager);
        await EventKit.ShouldBeProblemAsync(await kit.AssignManagerAsync(id, Guid.NewGuid()), HttpStatusCode.UnprocessableEntity,
            ProblemTypes.NotAVenueManager);

        // A venue manager cannot assign managers (users.manage), not even to themselves.
        var (manager, ownId) = await kit.NewVenueManagerAsync();
        (await kit.AssignManagerAsync(id, ownId, manager)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var unassigned = await EventKit.JsonAsync(await kit.AssignManagerAsync(id, null));
        unassigned["managerId"].Should().BeNull();
        var audit = await fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "venue.manager_assigned" && a.EntityId == id.ToString()));
        audit.Should().Be(2);
    }

    [Fact]
    public async Task Venue_input_is_validated_and_rates_must_be_in_the_platform_currency()
    {
        var admin = await kit.AdminAsync();
        var badZone = await AuthApi.PostAsync(kit.Client, "/api/v1/venues", VenueKit.VenueBody(timeZone: "Sri Lanka Standard Time"), admin);
        badZone.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var badRate = await AuthApi.PostAsync(kit.Client, "/api/v1/venues", VenueKit.VenueBody(hourlyRate: "12.345"), admin);
        badRate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var floatRate = await AuthApi.PostAsync(kit.Client, "/api/v1/venues",
            new { name = "x", addressLine1 = "a", city = "c", country = "LK", capacity = 1, hourlyRate = 12.5, timeZone = "UTC" }, admin);
        floatRate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var usd = await AuthApi.PostAsync(kit.Client, "/api/v1/venues", VenueKit.VenueBody(currency: "USD"), admin);
        await EventKit.ShouldBeProblemAsync(usd, HttpStatusCode.UnprocessableEntity, ProblemTypes.CurrencyNotAllowed);
        var unknownFeature = await AuthApi.PostAsync(kit.Client, "/api/v1/venues", VenueKit.VenueBody(features: [Guid.NewGuid()]), admin);
        unknownFeature.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Soft_delete_is_refused_while_future_reservations_are_active_and_frees_the_slug()
    {
        var venue = await kit.CreateVenueAsync(name: "Reusable Slug Hall");
        var id = venue["id"]!.GetValue<Guid>();
        var slug = venue["slug"]!.GetValue<string>();
        var (_, reservationId, _, _) = await kit.HeldAsync(id);
        var admin = await kit.AdminAsync();

        var refused = await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{id}", null, admin);
        await EventKit.ShouldBeProblemAsync(refused, HttpStatusCode.Conflict, ProblemTypes.VenueInUse);

        (await kit.ReleaseAsync(reservationId, admin, "testing delete")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{id}", null, admin)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/venues/{id}", admin)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var again = await kit.CreateVenueAsync(name: "Reusable Slug Hall");
        again["slug"]!.GetValue<string>().Should().Be(slug, "the slug is unique among live venues only");
    }

    [Fact]
    public async Task An_expired_hold_does_not_stop_a_delete()
    {
        var id = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, reservationId, _, _) = await kit.HeldAsync(id);
        await kit.ExpireHoldAsync(reservationId);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{id}", null, await kit.AdminAsync()))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task The_venue_list_filters_by_city_capacity_features_and_active()
    {
        var city = $"Filtertown{Guid.NewGuid():N}"[..20];
        var big = await kit.CreateVenueAsync(city: city, capacity: 500, features: ["PROJECTOR", "WIFI"]);
        await kit.CreateVenueAsync(city: city, capacity: 50, features: ["WIFI"]);
        var token = await kit.TokenAsync(EventKit.Organizer);

        var all = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues?city={city.ToUpperInvariant()}", token));
        all["totalCount"]!.GetValue<int>().Should().Be(2);
        var withBoth = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues?city={city}&features=projector,WIFI", token));
        withBoth["items"]!.AsArray().Select(v => v!["id"]!.GetValue<Guid>()).Should().Equal(big["id"]!.GetValue<Guid>());
        var large = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues?city={city}&minCapacity=100&sort=capacity:desc", token));
        large["totalCount"]!.GetValue<int>().Should().Be(1);
        var unknown = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/venues?city={city}&features=NO_SUCH_FEATURE", token));
        unknown["totalCount"]!.GetValue<int>().Should().Be(0);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/venues?sort=hourlyRate", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthApi.GetAsync(kit.Client, "/api/v1/venues?features=bad-code", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Features_are_managed_by_venue_managers_and_in_use_ones_deleted_only_by_the_admin()
    {
        var (manager, _) = await kit.NewVenueManagerAsync();
        var code = ("TEST_" + Guid.NewGuid().ToString("N")[..8]).ToUpperInvariant();
        var created = await AuthApi.PostAsync(kit.Client, "/api/v1/venue-features", new { code = code.ToLowerInvariant(), name = "Test feature" }, manager);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var feature = await EventKit.JsonAsync(created);
        feature["code"]!.GetValue<string>().Should().Be(code);
        var id = feature["id"]!.GetValue<Guid>();

        var duplicate = await AuthApi.PostAsync(kit.Client, "/api/v1/venue-features", new { code, name = "Again" }, manager);
        await EventKit.ShouldBeProblemAsync(duplicate, HttpStatusCode.Conflict, ProblemTypes.DuplicateCode);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Put, $"/api/v1/venue-features/{id}", new { code, name = "Renamed" }, manager))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        await kit.CreateVenueAsync(features: [code]);
        var inUse = await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venue-features/{id}", null, manager);
        await EventKit.ShouldBeProblemAsync(inUse, HttpStatusCode.Conflict, ProblemTypes.FeatureInUse);
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venue-features/{id}", null, await kit.AdminAsync()))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await fixture.Database.WithDbAsync(db => db.VenueFeatureLinks.CountAsync(l => l.FeatureId == id))).Should().Be(0);

        var unused = await EventKit.JsonAsync(await AuthApi.PostAsync(kit.Client, "/api/v1/venue-features", new { code = code + "_2", name = "Unused" }, manager));
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venue-features/{unused["id"]}", null, manager))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Blocks_cannot_overlap_and_cannot_cover_an_active_reservation()
    {
        var id = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var first = await kit.BlockAsync(id, VenueKit.Slot(2, 8), VenueKit.Slot(2, 12));
        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());

        var overlap = await kit.BlockAsync(id, VenueKit.Slot(2, 10), VenueKit.Slot(2, 14));
        await EventKit.ShouldBeProblemAsync(overlap, HttpStatusCode.Conflict, ProblemTypes.BlockOverlap);
        (await EventKit.JsonAsync(overlap))["conflict"]!["from"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(VenueKit.Slot(2, 8));
        (await kit.BlockAsync(id, VenueKit.Slot(2, 12), VenueKit.Slot(2, 13))).StatusCode.Should().Be(HttpStatusCode.Created, "back-to-back blocks are fine");

        var (_, _, from, to) = await kit.HeldAsync(id);
        var overReservation = await kit.BlockAsync(id, from.AddHours(1), to.AddHours(1));
        await EventKit.ShouldBeProblemAsync(overReservation, HttpStatusCode.Conflict, ProblemTypes.VenueBlockConflict);
        var conflict = (await EventKit.JsonAsync(overReservation))["conflict"]!;
        conflict["from"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(from);
        conflict["to"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(to);
        conflict["eventTitle"]!.GetValue<string>().Should().StartWith("Test event");

        var blocks = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/venues/{id}/blocks?from={EventKit.Iso(VenueKit.Slot(2))}&to={EventKit.Iso(VenueKit.Slot(3))}", await kit.AdminAsync()));
        blocks.AsArray().Should().HaveCount(2);
        var blockId = blocks.AsArray()[0]!["id"]!.GetValue<Guid>();
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/venues/{id}/blocks/{blockId}", null, await kit.AdminAsync()))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "venue.block_deleted" && a.EntityId == blockId.ToString())))
            .Should().Be(1);
    }
}
