using EventFlow.Application.Common;
using EventFlow.Infrastructure.Persistence;
using EventFlow.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EventFlow.IntegrationTests.Database;

/// <summary>Group 12: optimistic concurrency with the xmin system column.</summary>
public class ConcurrencyTokenTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    [Fact]
    public async Task Second_writer_with_a_stale_row_version_gets_a_concurrency_conflict()
    {
        const string slug = "demo-draft-product-meetup";
        await using var scopeA = fixture.Services.CreateAsyncScope();
        await using var scopeB = fixture.Services.CreateAsyncScope();
        var a = scopeA.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var b = scopeB.ServiceProvider.GetRequiredService<EventFlowDbContext>();

        var eventA = await a.Events.SingleAsync(e => e.Slug == slug);
        var eventB = await b.Events.SingleAsync(e => e.Slug == slug);
        var originalVersion = eventA.RowVersion;
        originalVersion.Should().NotBe(0u);

        eventA.Title = "First writer";
        await a.SaveChangesAsync();
        eventA.RowVersion.Should().NotBe(originalVersion, "xmin changes with every update");

        eventB.Title = "Second writer";
        var failure = await FluentActions.Awaiting(() => b.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure.Which)
            .Should().Be(DatabaseErrorKind.ConcurrencyConflict);

        (await fixture.ScalarAsync<string>($"SELECT title FROM events WHERE slug = '{slug}'")).Should().Be("First writer");
    }
}

/// <summary>Group 13: soft-deleted rows disappear from normal queries but stay in the database.</summary>
public class SoftDeleteTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    [Fact]
    public async Task Soft_deleted_venue_is_hidden_by_the_query_filter_and_its_slug_can_be_reused()
    {
        await fixture.WithDbAsync(async db =>
        {
            var venue = await db.Venues.SingleAsync(v => v.Slug == "demo-jaffna-civic-auditorium");
            venue.DeletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        });

        await fixture.WithDbAsync(async db =>
        {
            (await db.Venues.AnyAsync(v => v.Slug == "demo-jaffna-civic-auditorium")).Should().BeFalse();
            (await db.Venues.IgnoreQueryFilters().AnyAsync(v => v.Slug == "demo-jaffna-civic-auditorium")).Should().BeTrue();
            (await db.Venues.CountAsync()).Should().Be(5);

            // The slug is free again for a live venue.
            var deleted = await db.Venues.IgnoreQueryFilters().AsNoTracking().SingleAsync(v => v.Slug == "demo-jaffna-civic-auditorium");
            db.Venues.Add(new Domain.Venues.Venue
            {
                Name = "Replacement venue", Slug = deleted.Slug, AddressLine1 = deleted.AddressLine1, City = deleted.City,
                Country = deleted.Country, Capacity = 100, HourlyRate = 1_000m, Currency = "LKR", TimeZone = deleted.TimeZone,
            });
            await db.SaveChangesAsync();
            (await db.Venues.IgnoreQueryFilters().CountAsync(v => v.Slug == "demo-jaffna-civic-auditorium")).Should().Be(2);
        });
    }

    [Fact]
    public async Task Every_soft_deletable_entity_has_a_query_filter()
    {
        await fixture.WithDbAsync(db =>
        {
            var softDeletable = db.Model.GetEntityTypes()
                .Where(t => typeof(Domain.Common.ISoftDeletable).IsAssignableFrom(t.ClrType))
                .ToList();

            softDeletable.Should().NotBeEmpty();
            softDeletable.Should().OnlyContain(t => t.GetDeclaredQueryFilters().Count > 0);
            return Task.CompletedTask;
        });
    }
}
