using EventFlow.Domain.Inventory;
using FluentAssertions;

namespace EventFlow.UnitTests.Notifications;

/// <summary>Phase 11: which shortage segments are new or worse than before (they trigger a notification).</summary>
public class ShortageComparisonTests
{
    private static DateTime At(int hour) => new(2027, 3, 1, hour, 0, 0, DateTimeKind.Utc);

    private static bool Worse(int from, int to, int shortfall, params (int From, int To, int Shortfall)[] before) =>
        PeakDemand.IsWorse(At(from), At(to), shortfall, before.Select(b => (At(b.From), At(b.To), b.Shortfall)).ToList());

    [Fact]
    public void A_shortage_where_there_was_none_is_worse() => Worse(9, 12, 1).Should().BeTrue();

    [Fact]
    public void The_same_or_a_smaller_shortage_is_not_worse()
    {
        Worse(9, 12, 2, (9, 12, 2)).Should().BeFalse();
        Worse(9, 12, 1, (9, 12, 2)).Should().BeFalse();
        Worse(10, 11, 2, (9, 12, 2)).Should().BeFalse("a narrower piece of the same shortage");
        Worse(9, 12, 2, (9, 10, 2), (10, 12, 3)).Should().BeFalse("cut differently");
    }

    [Fact]
    public void A_deeper_or_longer_shortage_is_worse()
    {
        Worse(9, 12, 3, (9, 12, 2)).Should().BeTrue();
        Worse(9, 13, 2, (9, 12, 2)).Should().BeTrue("the last hour was not short before");
        Worse(9, 12, 2, (9, 10, 2), (11, 12, 2)).Should().BeTrue("there was a gap");
    }
}
