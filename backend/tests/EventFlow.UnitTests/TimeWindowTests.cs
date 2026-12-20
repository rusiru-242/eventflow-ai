using EventFlow.Domain.Common;
using FluentAssertions;

namespace EventFlow.UnitTests;

public class TimeWindowTests
{
    private static DateTime At(int hour, int minute = 0) => new(2027, 3, 14, hour, minute, 0, DateTimeKind.Utc);

    private static TimeWindow W(int from, int to) => new(At(from), At(to));

    [Theory]
    [InlineData(10, 12, 12, 14, false)] // back to back: half-open windows touch but do not overlap
    [InlineData(12, 14, 10, 12, false)]
    [InlineData(10, 12, 11, 13, true)]
    [InlineData(10, 14, 11, 12, true)] // containment
    [InlineData(11, 12, 10, 14, true)]
    [InlineData(10, 12, 10, 12, true)] // identical
    [InlineData(10, 11, 13, 14, false)]
    public void Overlap_is_symmetric_and_half_open(int a1, int a2, int b1, int b2, bool expected)
    {
        W(a1, a2).Overlaps(W(b1, b2)).Should().Be(expected);
        W(b1, b2).Overlaps(W(a1, a2)).Should().Be(expected);
    }

    [Fact]
    public void One_minute_of_overlap_counts()
    {
        new TimeWindow(At(10), At(12, 1)).Overlaps(W(12, 14)).Should().BeTrue();
        new TimeWindow(At(10), At(11, 59)).Overlaps(W(12, 14)).Should().BeFalse();
    }

    [Fact]
    public void Non_UTC_and_empty_windows_are_rejected()
    {
        FluentActions.Invoking(() => new TimeWindow(DateTime.SpecifyKind(At(10), DateTimeKind.Unspecified), At(11))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new TimeWindow(At(10), At(10))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new TimeWindow(At(11), At(10))).Should().Throw<ArgumentException>();
    }
}
