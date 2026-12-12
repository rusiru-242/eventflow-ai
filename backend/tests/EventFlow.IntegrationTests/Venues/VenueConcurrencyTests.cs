using System.Net;
using EventFlow.Domain.Common;
using EventFlow.IntegrationTests.Auth;
using EventFlow.IntegrationTests.Events;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Venues;

/// <summary>§7 test 5: parallel holds for one slot, parallel block and hold, parallel holds for one event. Each repeated.</summary>
public class VenueConcurrencyTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const int Rounds = 10;

    private readonly VenueKit kit = new(fixture);

    [Theory]
    [InlineData(2)]
    [InlineData(20)]
    public async Task Parallel_holds_for_the_same_slot_give_exactly_one_reservation(int parallel)
    {
        var events = new List<Guid>();
        for (var i = 0; i < parallel * Rounds; i++)
        {
            events.Add((await kit.DraftEventAsync(withDates: false)).Id);
        }

        var token = await kit.TokenAsync(EventKit.Organizer);
        for (var round = 0; round < Rounds; round++)
        {
            var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
            var from = VenueKit.Slot(10 + round, 9);
            var to = from.AddHours(3);
            var responses = await Task.WhenAll(events.Skip(round * parallel).Take(parallel)
                .Select(e => kit.HoldAsync(e, venue, from, to, token)));

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1, $"round {round}");
            foreach (var failure in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            {
                failure.StatusCode.Should().Be(HttpStatusCode.Conflict, await failure.Content.ReadAsStringAsync());
                (await EventKit.ProblemTypeAsync(failure)).Should().Be("venue-conflict");
            }

            (await ActiveAsync(venue)).Should().Be(1);
        }
    }

    [Fact]
    public async Task A_parallel_block_and_hold_for_the_same_slot_let_exactly_one_through()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        var admin = await kit.AdminAsync();
        var outcomes = new List<string>();
        for (var round = 0; round < Rounds * 2; round++)
        {
            var venue = (await kit.CreateVenueAsync())["id"]!.GetValue<Guid>();
            var ev = await kit.DraftEventAsync(withDates: false);
            var from = VenueKit.Slot(5, round);
            var to = from.AddHours(2);

            var hold = kit.HoldAsync(ev.Id, venue, from, to, token);
            var block = kit.BlockAsync(venue, from.AddMinutes(30), to.AddMinutes(30), admin);
            var responses = await Task.WhenAll(hold, block);

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1, $"round {round}");
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.Created);
            loser.StatusCode.Should().Be(HttpStatusCode.Conflict, await loser.Content.ReadAsStringAsync());
            var type = await EventKit.ProblemTypeAsync(loser);
            type.Should().BeOneOf("venue-blocked", "venue-block-conflict");
            outcomes.Add(type!);

            var blocks = await fixture.Database.WithDbAsync(db => db.VenueBlocks.CountAsync(b => b.VenueId == venue));
            (blocks + await ActiveAsync(venue)).Should().Be(1);
        }

        outcomes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Parallel_holds_for_one_event_at_different_venues_give_one_reservation()
    {
        var token = await kit.TokenAsync(EventKit.Organizer);
        for (var round = 0; round < Rounds; round++)
        {
            var ev = await kit.DraftEventAsync(withDates: false);
            var venues = new List<Guid>();
            for (var i = 0; i < 5; i++)
            {
                venues.Add((await kit.CreateVenueAsync())["id"]!.GetValue<Guid>());
            }

            var from = VenueKit.Slot(20, 10);
            var responses = await Task.WhenAll(venues.Select(v => kit.HoldAsync(ev.Id, v, from, from.AddHours(2), token)));

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1, $"round {round}");
            foreach (var failure in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            {
                (await EventKit.ProblemTypeAsync(failure)).Should().Be("reservation-exists", await failure.Content.ReadAsStringAsync());
            }

            (await fixture.Database.WithDbAsync(db => db.VenueReservations.CountAsync(
                r => r.EventId == ev.Id && (r.Status == BookingStatus.Held || r.Status == BookingStatus.Confirmed)))).Should().Be(1);
        }
    }

    private Task<int> ActiveAsync(Guid venueId) =>
        fixture.Database.WithDbAsync(db => db.VenueReservations.CountAsync(
            r => r.VenueId == venueId && (r.Status == BookingStatus.Held || r.Status == BookingStatus.Confirmed)));
}
