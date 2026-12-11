using EventFlow.Domain.Events;
using EventFlow.Domain.Venues;
using EventFlow.Infrastructure.Identity;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventFlow.IntegrationTests.Infrastructure;

public static class TestData
{
    /// <summary>A fixed point far in the future, so test bookings never meet seeded data.</summary>
    public static DateTime At(int day, int hour = 0) =>
        new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(day).AddHours(hour);

    public static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..(prefix.Length + 13)];

    /// <summary>Creates a user, category, venue and event through EF (interceptors included).</summary>
    public static Task<(Guid VenueId, Guid EventId, Guid UserId)> CreateVenueAndEventAsync(DatabaseFixture fixture) =>
        fixture.WithDbAsync(async db =>
        {
            var email = $"{Unique("user")}@example.test";
            var user = new ApplicationUser
            {
                UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(),
            };
            var category = new EventCategory { Name = Unique("Category"), Slug = Unique("category") };
            var venue = new Venue
            {
                Name = "Test venue",
                Slug = Unique("venue"),
                AddressLine1 = "1 Test Road",
                City = "Colombo",
                Country = "LK",
                Capacity = 100,
                HourlyRate = 1_000m,
                Currency = "LKR",
                TimeZone = "Asia/Colombo",
            };
            var ev = new Event
            {
                OrganizerId = user.Id,
                CategoryId = category.Id,
                Title = "Test event",
                Slug = Unique("event"),
            };
            db.AddRange(user, category, venue, ev);
            await db.SaveChangesAsync();
            return (venue.Id, ev.Id, user.Id);
        });

    public static async Task InsertReservationAsync(
        NpgsqlConnection connection, Guid venueId, Guid eventId, DateTime start, DateTime end, string status = "Held",
        NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO venue_reservations (id, venue_id, event_id, during, status, hold_expires_at, price, currency)
            VALUES (@id, @venue, @event, tstzrange(@start, @end, '[)'), @status, @hold, 0, 'LKR')
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("venue", venueId);
        command.Parameters.AddWithValue("event", eventId);
        command.Parameters.AddWithValue("start", start);
        command.Parameters.AddWithValue("end", end);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("hold", status == "Held" ? start : DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    public static async Task InsertBlockAsync(
        NpgsqlConnection connection, Guid venueId, DateTime start, DateTime end, NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO venue_blocks (id, venue_id, during, reason) VALUES (@id, @venue, tstzrange(@start, @end, '[)'), 'test')",
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("venue", venueId);
        command.Parameters.AddWithValue("start", start);
        command.Parameters.AddWithValue("end", end);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Asserts that the action fails with the given SQLSTATE (and constraint, when given).</summary>
    public static async Task<PostgresException> ShouldFailWithAsync(Func<Task> action, string sqlState, string? constraint = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        var exception = await FluentActions.Awaiting(action).Should().ThrowAsync<PostgresException>();
        exception.Which.SqlState.Should().Be(sqlState, exception.Which.MessageText);
        if (constraint is not null)
        {
            exception.Which.ConstraintName.Should().Be(constraint);
        }

        return exception.Which;
    }

    /// <summary>Asserts that SaveChanges fails with a DbUpdateException wrapping the given SQLSTATE.</summary>
    public static async Task<DbUpdateException> ShouldFailSaveWithAsync(Func<Task> action, string sqlState)
    {
        ArgumentNullException.ThrowIfNull(action);
        var exception = await FluentActions.Awaiting(action).Should().ThrowAsync<DbUpdateException>();
        exception.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.SqlState.Should().Be(sqlState);
        return exception.Which;
    }

    public static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return await command.ExecuteNonQueryAsync();
    }
}
