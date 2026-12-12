using System.Net;
using EventFlow.Domain.Attendance;
using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace EventFlow.IntegrationTests.Events;

/// <summary>§7 tests 6 and 9: no overselling under load, unique waitlist positions, atomic promotion.</summary>
public class ConcurrencyTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    private const int Seats = 10;
    private const int Buyers = 50;
    private const int Rounds = 10;

    private readonly EventKit kit = new(fixture);

    [Fact]
    public async Task Fifty_parallel_registrations_for_ten_seats_sell_exactly_ten_every_time()
    {
        var users = await UsersAsync(Buyers);
        for (var round = 0; round < Rounds; round++)
        {
            var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: Seats);
            var responses = await Task.WhenAll(users.Select(u => kit.RegisterAsync(eventId, ticketTypeId, u.Token)));

            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(Seats, $"round {round}");
            var failures = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();
            failures.Should().HaveCount(Buyers - Seats);
            foreach (var failure in failures)
            {
                failure.StatusCode.Should().Be(HttpStatusCode.Conflict, await failure.Content.ReadAsStringAsync());
                (await EventKit.ProblemTypeAsync(failure)).Should().Be("sold-out");
            }

            await fixture.Database.WithDbAsync(async db =>
            {
                (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(Seats);
                (await db.EventRegistrations.CountAsync(r => r.EventId == eventId && r.Status == RegistrationStatus.Registered))
                    .Should().Be(Seats);
                (await db.Tickets.CountAsync(t => db.EventRegistrations.Any(r => r.Id == t.RegistrationId && r.EventId == eventId)))
                    .Should().Be(Seats);
            });
        }
    }

    [Fact]
    public async Task Parallel_duplicate_registrations_by_one_user_create_one()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 5);
        var user = await kit.NewUserAsync();
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => kit.RegisterAsync(eventId, ticketTypeId, user.Token)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        await fixture.Database.WithDbAsync(async db =>
            (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(1));
    }

    [Fact]
    public async Task Parallel_waitlist_joins_get_unique_consecutive_positions()
    {
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: 1);
        var holder = await kit.NewUserAsync();
        (await kit.RegisterAsync(eventId, ticketTypeId, holder.Token)).EnsureSuccessStatusCode();

        var waiters = await UsersAsync(20);
        var responses = await Task.WhenAll(waiters.Select(u => kit.JoinWaitlistAsync(eventId, ticketTypeId, u.Token)));
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created);

        var positions = await fixture.Database.WithDbAsync(db =>
            db.Waitlist.Where(w => w.TicketTypeId == ticketTypeId).Select(w => w.Position).ToListAsync());
        positions.Should().BeEquivalentTo(Enumerable.Range(1, 20));
    }

    [Fact]
    public async Task Parallel_cancellations_promote_each_waiting_user_exactly_once()
    {
        const int capacity = 5;
        var (eventId, ticketTypeId) = await kit.PublishedEventAsync(capacity: capacity);
        var holders = await UsersAsync(capacity);
        var registrations = new List<(string Token, Guid Id)>();
        foreach (var holder in holders)
        {
            var body = await EventKit.JsonAsync(await kit.RegisterAsync(eventId, ticketTypeId, holder.Token));
            registrations.Add((holder.Token, body["id"]!.GetValue<Guid>()));
        }

        var waiters = await UsersAsync(3);
        foreach (var waiter in waiters)
        {
            (await kit.JoinWaitlistAsync(eventId, ticketTypeId, waiter.Token)).EnsureSuccessStatusCode();
        }

        var cancels = await Task.WhenAll(registrations.Select(r =>
            AuthApi.SendAsync(kit.Client, HttpMethod.Delete, $"/api/v1/registrations/{r.Id}", null, r.Token)));
        cancels.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.NoContent);

        await fixture.Database.WithDbAsync(async db =>
        {
            // 5 seats freed, 3 waiting users promoted (one seat each), 2 seats free again.
            (await db.TicketTypes.FindAsync(ticketTypeId))!.Sold.Should().Be(3);
            var active = await db.EventRegistrations.Where(r => r.EventId == eventId && r.Status == RegistrationStatus.Registered)
                .Select(r => r.UserId).ToListAsync();
            active.Should().BeEquivalentTo(waiters.Select(w => w.Id));
            (await db.Waitlist.CountAsync(w => w.EventId == eventId && w.PromotedAt == null)).Should().Be(0);
            (await db.OutboxMessages.Where(o => o.Type == "registration.promoted").Select(o => o.Payload).ToListAsync()).Count(p => p.Contains(eventId.ToString()))
                .Should().Be(3);
        });
    }

    private async Task<List<(string Email, string Token, Guid Id)>> UsersAsync(int count)
    {
        var users = new List<(string, string, Guid)>();
        foreach (var chunk in Enumerable.Range(0, count).Chunk(10))
        {
            users.AddRange(await Task.WhenAll(chunk.Select(_ => kit.NewUserAsync("load"))));
        }

        return users;
    }
}
