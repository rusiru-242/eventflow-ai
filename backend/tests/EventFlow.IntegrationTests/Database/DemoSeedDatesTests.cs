using EventFlow.IntegrationTests.Auth;
using FluentAssertions;
using Npgsql;

namespace EventFlow.IntegrationTests.Database;

/// <summary>
/// The demo seed is relative to the day it runs (<c>today + N days</c>), never to a fixed calendar date, so it does not rot:
/// whatever day the seed runs, upcoming demo events are in the future and the completed one is in the past.
/// </summary>
public class DemoSeedDatesTests(AuthFixture fixture) : IClassFixture<AuthFixture>
{
    [Fact]
    public async Task Demo_events_are_placed_relative_to_the_day_of_seeding()
    {
        await using var connection = new NpgsqlConnection(fixture.Database.AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT slug, status, starts_at FROM events WHERE slug LIKE 'demo-%' AND starts_at IS NOT NULL", connection);
        var rows = new List<(string Slug, string Status, DateTime StartsAt)>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetString(0), reader.GetValue(1).ToString()!, reader.GetDateTime(2)));
            }
        }

        rows.Should().HaveCountGreaterThan(5, "the demo seed ran");
        var now = DateTime.UtcNow;
        foreach (var (slug, status, startsAt) in rows)
        {
            var days = (startsAt - now).TotalDays;
            if (status.Contains("Completed", StringComparison.OrdinalIgnoreCase))
            {
                days.Should().BeInRange(-60, -1, $"{slug} is a past event");
            }
            else
            {
                days.Should().BeInRange(1, 120, $"{slug} ({status}) is an upcoming event, whatever day the seed runs");
            }
        }
    }
}
