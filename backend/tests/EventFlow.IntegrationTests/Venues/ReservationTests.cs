using System.Net;
using EventFlow.Application.Common;
using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>§7 tests 4 and 6: holds and their rules, confirmation, release, hold extension and the calendars.</summary>
public class ReservationTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private readonly VenueKit kit = new(fixture);

    [Fact]
    public async Task A_hold_is_created_priced_audited_and_queued_for_notification()
    {
        var venue = (await kit.CreateVenueAsync(hourlyRate: "1500.00", dailyRate: "10000.00"))["id"]!.GetValue<Guid>();
        var ev = await kit.DraftEventAsync();
        var from = ev.StartsAt.AddHours(-1);
        var to = ev.EndsAt.AddHours(1); // 6 hours: 9000.00 hourly is cheaper than 10000.00 daily
        var before = DateTime.UtcNow;

        var response = await kit.HoldAsync(ev.Id, venue, from, to);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var hold = await EventKit.JsonAsync(response);
        hold["status"]!.GetValue<string>().Should().Be("Held");
        hold["price"]!.GetValue<string>().Should().Be("9000.00");
        hold["currency"]!.GetValue<string>().Should().Be("LKR");
        hold["from"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(from);
        hold["holdExpiresAt"]!.GetValue<DateTime>().ToUniversalTime().Should().BeCloseTo(before.AddHours(72), TimeSpan.FromMinutes(1));
        var id = hold["id"]!.GetValue<Guid>();

        (await fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "reservation.held" && a.EntityId == id.ToString())))
            .Should().Be(1);
        var outbox = await fixture.Database.WithDbAsync(db => db.OutboxMessages.Where(o => o.Type == "reservation.held").Select(o => o.Payload).ToListAsync());
        outbox.Should().Contain(p => p.Contains(id.ToString()));
    }

    [Fact]
    public async Task Overlaps_blocks_capacity_dates_and_one_reservation_per_event_are_enforced()
    {
        var venue = (await kit.CreateVenueAsync(capacity: 100))["id"]!.GetValue<Guid>();
        var (eventId, _, from, to) = await kit.HeldAsync(venue);

        // Another event, overlapping window: venue-conflict with the conflicting window.
        var other = await kit.DraftEventAsync(withDates: false);
        var overlap = await kit.HoldAsync(other.Id, venue, from.AddHours(2), to.AddHours(2));
        await EventKit.ShouldBeProblemAsync(overlap, HttpStatusCode.Conflict, ProblemTypes.VenueConflict);
        var conflict = (await EventKit.JsonAsync(overlap))["conflict"]!;
        conflict["from"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(from);
        conflict["to"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(to);
        conflict["eventTitle"].Should().BeNull("the organizer of another event must not learn its title");

        // Back to back is fine.
        (await kit.HoldAsync(other.Id, venue, to, to.AddHours(3))).StatusCode.Should().Be(HttpStatusCode.Created);

        // A block: venue-blocked with the block's window.
        var blockFrom = to.AddDays(2);
        (await kit.BlockAsync(venue, blockFrom, blockFrom.AddHours(8))).EnsureSuccessStatusCode();
        var third = await kit.DraftEventAsync(withDates: false);
        var blocked = await kit.HoldAsync(third.Id, venue, blockFrom.AddHours(4), blockFrom.AddHours(10));
        await EventKit.ShouldBeProblemAsync(blocked, HttpStatusCode.Conflict, ProblemTypes.VenueBlocked);
        (await EventKit.JsonAsync(blocked))["conflict"]!["from"]!.GetValue<DateTime>().ToUniversalTime().Should().Be(blockFrom);

        // Too many people for the venue.
        var crowd = await kit.DraftEventAsync(expectedAttendance: 500, withDates: false);
        var small = await kit.HoldAsync(crowd.Id, venue, to.AddDays(5), to.AddDays(5).AddHours(2));
        await EventKit.ShouldBeProblemAsync(small, HttpStatusCode.Conflict, ProblemTypes.CapacityTooSmall);
        (await EventKit.JsonAsync(small))["capacity"]!.GetValue<int>().Should().Be(100);

        // The window must cover the event's dates.
        var dated = await kit.DraftEventAsync(startsIn: TimeSpan.FromDays(60));
        var tooShort = await kit.HoldAsync(dated.Id, venue, dated.StartsAt.AddHours(1), dated.EndsAt);
        await EventKit.ShouldBeProblemAsync(tooShort, HttpStatusCode.UnprocessableEntity, ProblemTypes.WindowDoesNotCoverEvent);

        // The first event already has an active reservation (here, of the same dates at another venue).
        var elsewhere = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var second = await kit.HoldAsync(eventId, elsewhere, from, to);
        await EventKit.ShouldBeProblemAsync(second, HttpStatusCode.Conflict, ProblemTypes.ReservationExists);
    }

    [Fact]
    public async Task Holds_are_refused_for_unknown_inactive_or_foreign_targets_and_bad_windows()
    {
        var venue = await kit.CreateVenueAsync();
        var venueId = venue["id"]!.GetValue<Guid>();
        var ev = await kit.DraftEventAsync(withDates: false);
        var from = VenueKit.Slot(50, 8);

        await EventKit.ShouldBeProblemAsync(await kit.HoldAsync(ev.Id, Guid.NewGuid(), from, from.AddHours(2)), HttpStatusCode.NotFound, ProblemTypes.NotFound);
        var foreign = await kit.Events.NewOrganizerAsync();
        (await kit.HoldAsync(ev.Id, venueId, from, from.AddHours(2), foreign.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kit.HoldAsync(ev.Id, venueId, DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(2))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.HoldAsync(ev.Id, venueId, from, from.AddDays(40))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await kit.Events.PostIdempotentAsync($"/api/v1/events/{ev.Id}/reservations", new { venueId, from = EventKit.Iso(from), to = EventKit.Iso(from.AddHours(1)) },
            await kit.TokenAsync(EventKit.Organizer), key: null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var admin = await kit.AdminAsync();
        (await kit.Events.SendWithIfMatchAsync(HttpMethod.Put, $"/api/v1/venues/{venueId}", VenueKit.VenueBody(isActive: false), admin,
            $"\"{venue["version"]!.GetValue<string>()}\"")).EnsureSuccessStatusCode();
        await EventKit.ShouldBeProblemAsync(await kit.HoldAsync(ev.Id, venueId, from, from.AddHours(2)), HttpStatusCode.Conflict, ProblemTypes.VenueInactive);

        var scheduled = await kit.DraftEventAsync(startsIn: TimeSpan.FromDays(70));
        await kit.Events.AddTicketTypeAsync(scheduled.Id);
        await kit.MoveEventAsync(scheduled.Id, EventStatus.Scheduled);
        var active = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        await EventKit.ShouldBeProblemAsync(await kit.HoldAsync(scheduled.Id, active, scheduled.StartsAt, scheduled.EndsAt),
            HttpStatusCode.Conflict, ProblemTypes.EventNotReservable);
    }

    [Fact]
    public async Task A_retried_hold_with_the_same_key_replays_the_first_answer()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var ev = await kit.DraftEventAsync();
        var key = Guid.NewGuid().ToString();
        var first = await kit.HoldAsync(ev.Id, venue, ev.StartsAt, ev.EndsAt, key: key);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var replay = await kit.HoldAsync(ev.Id, venue, ev.StartsAt, ev.EndsAt, key: key);
        replay.StatusCode.Should().Be(HttpStatusCode.Created);
        replay.Headers.GetValues("Idempotent-Replayed").Should().Equal("true");
        (await EventKit.JsonAsync(replay))["id"]!.GetValue<Guid>().Should().Be((await EventKit.JsonAsync(first))["id"]!.GetValue<Guid>());
        (await fixture.Database.WithDbAsync(db => db.VenueReservations.CountAsync(r => r.EventId == ev.Id))).Should().Be(1);

        var different = await kit.HoldAsync(ev.Id, venue, ev.StartsAt.AddHours(-1), ev.EndsAt, key: key);
        await EventKit.ShouldBeProblemAsync(different, HttpStatusCode.UnprocessableEntity, ProblemTypes.IdempotencyKeyMismatch);
    }

    [Fact]
    public async Task Only_unexpired_holds_are_confirmed_and_only_by_managers_of_the_venue()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var (otherManager, _) = await kit.NewVenueManagerAsync();
        var venue = (await kit.CreateVenueAsync(managerId: managerId))["id"]!.GetValue<Guid>();
        var (_, reservationId, _, _) = await kit.HeldAsync(venue);

        await EventKit.ShouldBeProblemAsync(await kit.ConfirmAsync(reservationId, otherManager), HttpStatusCode.Forbidden, ProblemTypes.Forbidden);
        (await kit.ConfirmAsync(reservationId, await kit.TokenAsync(EventKit.Organizer))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await kit.ConfirmAsync(Guid.NewGuid(), manager)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var confirmed = await kit.ConfirmAsync(reservationId, manager);
        confirmed.StatusCode.Should().Be(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        var body = await EventKit.JsonAsync(confirmed);
        body["status"]!.GetValue<string>().Should().Be("Confirmed");
        body["confirmedBy"]!.GetValue<Guid>().Should().Be(managerId);
        body["confirmedAt"].Should().NotBeNull();

        await EventKit.ShouldBeProblemAsync(await kit.ConfirmAsync(reservationId, manager), HttpStatusCode.Conflict, ProblemTypes.InvalidState);

        var (_, expiring, _, _) = await kit.HeldAsync(venue, startsIn: TimeSpan.FromDays(45));
        await kit.ExpireHoldAsync(expiring);
        await EventKit.ShouldBeProblemAsync(await kit.ConfirmAsync(expiring, manager), HttpStatusCode.Conflict, ProblemTypes.HoldExpired);
        (await fixture.Database.WithDbAsync(db => db.VenueReservations.FindAsync(expiring).AsTask()))!.Status.Should().Be(BookingStatus.Held);
        (await fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "reservation.confirmed" && a.EntityId == reservationId.ToString())))
            .Should().Be(1);
    }

    [Fact]
    public async Task Release_is_for_the_organizer_admins_and_managers_of_the_venue_and_frees_the_slot()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var (otherManager, _) = await kit.NewVenueManagerAsync();
        var venue = (await kit.CreateVenueAsync(managerId: managerId))["id"]!.GetValue<Guid>();
        var (_, first, from, to) = await kit.HeldAsync(venue);

        var foreign = await kit.Events.NewOrganizerAsync();
        await EventKit.ShouldBeProblemAsync(await kit.ReleaseAsync(first, foreign.Token), HttpStatusCode.NotFound, ProblemTypes.NotFound);
        await EventKit.ShouldBeProblemAsync(await kit.ReleaseAsync(first, otherManager), HttpStatusCode.Forbidden, ProblemTypes.Forbidden);

        var released = await kit.ReleaseAsync(first, await kit.TokenAsync(EventKit.Organizer), "Changed plans");
        released.StatusCode.Should().Be(HttpStatusCode.OK, await released.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(released))["status"]!.GetValue<string>().Should().Be("Released");
        await EventKit.ShouldBeProblemAsync(await kit.ReleaseAsync(first, manager), HttpStatusCode.Conflict, ProblemTypes.InvalidState);
        var audit = await fixture.Database.WithDbAsync(db => db.AuditLogs.Where(a => a.Action == "reservation.released" && a.EntityId == first.ToString())
            .Select(a => a.Changes).ToListAsync());
        audit.Should().ContainSingle().Which.Should().Contain("Changed plans");

        // The slot is free again, and a manager of the venue may release a confirmed reservation.
        var next = await kit.DraftEventAsync(withDates: false);
        var hold = await kit.HoldAsync(next.Id, venue, from, to);
        hold.StatusCode.Should().Be(HttpStatusCode.Created);
        var second = (await EventKit.JsonAsync(hold))["id"]!.GetValue<Guid>();
        (await kit.ConfirmAsync(second, manager)).EnsureSuccessStatusCode();
        (await kit.ReleaseAsync(second, manager)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Holds_are_extended_up_to_the_maximum_only()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var venue = (await kit.CreateVenueAsync(managerId: managerId))["id"]!.GetValue<Guid>();
        var (_, reservationId, _, _) = await kit.HeldAsync(venue);
        var hold = await fixture.Database.WithDbAsync(db => db.VenueReservations.AsNoTracking().FirstAsync(r => r.Id == reservationId));
        Task<HttpResponseMessage> Extend(DateTime until, string token) =>
            AuthApi.PostAsync(kit.Client, $"/api/v1/reservations/{reservationId}/extend-hold", new { holdExpiresAt = EventKit.Iso(until) }, token);

        var extended = await Extend(hold.HoldExpiresAt!.Value.AddDays(2), manager);
        extended.StatusCode.Should().Be(HttpStatusCode.OK, await extended.Content.ReadAsStringAsync());
        (await EventKit.JsonAsync(extended))["holdExpiresAt"]!.GetValue<DateTime>().ToUniversalTime()
            .Should().BeCloseTo(hold.HoldExpiresAt.Value.AddDays(2), TimeSpan.FromMilliseconds(5));

        await EventKit.ShouldBeProblemAsync(await Extend(hold.CreatedAt.AddDays(15), manager), HttpStatusCode.UnprocessableEntity, ProblemTypes.HoldExtensionLimit);
        (await Extend(hold.HoldExpiresAt.Value, manager)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the new expiry must be later");
        (await Extend(hold.CreatedAt.AddDays(10), await kit.TokenAsync(EventKit.Organizer))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await kit.ExpireHoldAsync(reservationId);
        await EventKit.ShouldBeProblemAsync(await Extend(hold.CreatedAt.AddDays(10), manager), HttpStatusCode.Conflict, ProblemTypes.HoldExpired);
    }

    [Fact]
    public async Task An_expired_hold_is_released_when_the_slot_is_booked_again()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var (_, expired, from, to) = await kit.HeldAsync(venue);
        await kit.ExpireHoldAsync(expired);

        var next = await kit.DraftEventAsync(withDates: false);
        var hold = await kit.HoldAsync(next.Id, venue, from, to);
        hold.StatusCode.Should().Be(HttpStatusCode.Created, await hold.Content.ReadAsStringAsync());
        (await fixture.Database.WithDbAsync(db => db.VenueReservations.FindAsync(expired).AsTask()))!.Status.Should().Be(BookingStatus.Released);
        (await fixture.Database.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "reservation.expired" && a.EntityId == expired.ToString())))
            .Should().Be(1);
    }

    [Fact]
    public async Task Cancelling_an_event_cancels_its_reservation_and_deleting_a_draft_releases_it()
    {
        var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
        var organizer = await kit.TokenAsync(EventKit.Organizer);
        var (cancelledEvent, cancelled, _, _) = await kit.HeldAsync(venue);
        (await kit.Events.TransitionAsync(cancelledEvent, "Cancelled", organizer, "Called off")).EnsureSuccessStatusCode();
        (await fixture.Database.WithDbAsync(db => db.VenueReservations.FindAsync(cancelled).AsTask()))!.Status.Should().Be(BookingStatus.Cancelled);
        (await fixture.Database.WithDbAsync(db => db.OutboxMessages.Where(o => o.Type == "reservation.cancelled").Select(o => o.Payload).ToListAsync()))
            .Should().Contain(p => p.Contains(cancelled.ToString()));

        var (deletedEvent, deleted, _, _) = await kit.HeldAsync(venue, startsIn: TimeSpan.FromDays(35));
        (await AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/events/{deletedEvent}", null, organizer)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await fixture.Database.WithDbAsync(db => db.VenueReservations.FindAsync(deleted).AsTask()))!.Status.Should().Be(BookingStatus.Released);
    }

    [Fact]
    public async Task The_calendar_is_scoped_for_venue_managers_and_shows_events_and_organizers()
    {
        var (manager, managerId) = await kit.NewVenueManagerAsync();
        var mine = (await kit.CreateVenueAsync(managerId: managerId))["id"]!.GetValue<Guid>();
        var (_, otherId) = await kit.NewVenueManagerAsync();
        var theirs = (await kit.CreateVenueAsync(managerId: otherId))["id"]!.GetValue<Guid>();
        var (mineEvent, mineReservation, from, to) = await kit.HeldAsync(mine);
        var (theirEvent, theirReservation, _, _) = await kit.HeldAsync(theirs);

        var managerView = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, "/api/v1/reservations?pageSize=100&status=Held", manager));
        var ids = managerView["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).ToList();
        ids.Should().Contain(mineReservation).And.NotContain(theirReservation);
        var item = managerView["items"]!.AsArray().First(i => i!["id"]!.GetValue<Guid>() == mineReservation)!;
        item["eventTitle"]!.GetValue<string>().Should().StartWith("Test event");
        item["organizerName"]!.GetValue<string>().Should().NotBeNullOrEmpty();
        item["price"]!.GetValue<string>().Should().MatchRegex(@"^\d+\.\d{2}$");

        var approverView = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client,
            $"/api/v1/reservations?pageSize=100&from={EventKit.Iso(from)}&to={EventKit.Iso(to)}", await kit.TokenAsync(EventKit.Approver)));
        approverView["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().Contain([mineReservation, theirReservation]);
        var byVenue = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/reservations?venueId={theirs}", await kit.AdminAsync()));
        byVenue["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).Should().Equal(theirReservation);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/reservations?from={EventKit.Iso(from)}", manager)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Per event: the organizer, managers of that venue; not another organizer or another venue's manager.
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{mineEvent}/reservations", await kit.TokenAsync(EventKit.Organizer)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var forManager = await EventKit.JsonAsync(await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{mineEvent}/reservations", manager));
        forManager.AsArray().Select(r => r!["id"]!.GetValue<Guid>()).Should().Equal(mineReservation);
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{theirEvent}/reservations", manager)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var foreign = await kit.Events.NewOrganizerAsync();
        (await AuthApi.GetAsync(kit.Client, $"/api/v1/events/{mineEvent}/reservations", foreign.Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
