using EventFlow.Domain.Common;
using EventFlow.Domain.Events;
using EventFlow.Infrastructure.Persistence;
using EventFlow.Infrastructure.Persistence.Interceptors;
using FluentAssertions;

namespace EventFlow.UnitTests.Persistence;

public sealed class UtcDateTimeInterceptorTests : IDisposable
{
    private readonly EventFlowDbContext _db = new DesignTimeDbContextFactory().CreateDbContext([DesignTimeDbContextFactory.OfflineArgument]);

    public void Dispose() => _db.Dispose();

    private Event NewEvent(DateTime? startsAt) => new()
    {
        OrganizerId = Guid.NewGuid(),
        CategoryId = Guid.NewGuid(),
        Title = "t",
        Slug = "t",
        StartsAt = startsAt,
        EndsAt = startsAt is { } start ? DateTime.SpecifyKind(start.AddHours(1), DateTimeKind.Utc) : null,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
    };

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Non_utc_values_are_rejected_naming_the_property_but_not_the_value(DateTimeKind kind)
    {
        var value = new DateTime(2031, 5, 6, 7, 8, 9, kind);
        _db.Events.Add(NewEvent(value));

        var act = () => UtcDateTimeInterceptor.Validate(_db);

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("Event.StartsAt").And.NotContain("2031");
    }

    [Fact]
    public void Utc_values_and_nulls_are_accepted()
    {
        _db.Events.Add(NewEvent(new DateTime(2031, 5, 6, 7, 8, 9, DateTimeKind.Utc)));
        _db.Events.Add(NewEvent(null));

        var act = () => UtcDateTimeInterceptor.Validate(_db);

        act.Should().NotThrow();
    }

    [Fact]
    public void Time_windows_require_utc_and_a_positive_length()
    {
        var utc = new DateTime(2031, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        FluentActions.Invoking(() => new TimeWindow(DateTime.SpecifyKind(utc, DateTimeKind.Local), utc.AddHours(1)))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new TimeWindow(utc, utc)).Should().Throw<ArgumentException>();
        new TimeWindow(utc, utc.AddHours(1)).Overlaps(new TimeWindow(utc.AddHours(1), utc.AddHours(2)))
            .Should().BeFalse("ranges are half-open, so back-to-back windows do not overlap");
    }
}
