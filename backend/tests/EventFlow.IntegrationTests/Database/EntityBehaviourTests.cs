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
        await using var scopeA = fixture.Services.CreateAsyncScope();
        await using var scopeB = fixture.Services.CreateAsyncScope();
        var a = scopeA.ServiceProvider.GetRequiredService<EventFlowDbContext>();
        var b = scopeB.ServiceProvider.GetRequiredService<EventFlowDbContext>();

        var venueA = await a.Venues.SingleAsync(v => v.Slug == "demo-negombo-beach-terrace");
        var venueB = await b.Venues.SingleAsync(v => v.Slug == "demo-negombo-beach-terrace");
        var originalVersion = venueA.RowVersion;
        originalVersion.Should().NotBe(0u);

        venueA.Capacity = 160;
        await a.SaveChangesAsync();
        venueA.RowVersion.Should().NotBe(originalVersion, "xmin changes with every update");

        venueB.Capacity = 170;
        var failure = await FluentActions.Awaiting(() => b.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
        fixture.Services.GetRequiredService<IDatabaseErrorClassifier>().Classify(failure.Which)
            .Should().Be(DatabaseErrorKind.ConcurrencyConflict);

        (await fixture.ScalarAsync<int>("SELECT capacity FROM venues WHERE slug = 'demo-negombo-beach-terrace'")).Should().Be(160);
    }
}

/// <summary>Group 13: soft-deleted rows disappear from normal queries but stay in the database.</summary>
public class SoftDeleteTests(SeededDatabaseFixture fixture) : IClassFixture<SeededDatabaseFixture>
{
    [Fact]
    public async Task Soft_deleted_venue_is_hidden_by_the_query_filter()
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
