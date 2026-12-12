using EventFlow.Domain.Inventory;
using EventFlow.Infrastructure.Common;
using EventFlow.Tests.Shared;
using FluentAssertions;

namespace EventFlow.UnitTests.Resources;

/// <summary>Exact peak demand, equipment cost, movement rules and the lock-order helper (pure code).</summary>
public class ResourceRulesTests
{
    private static readonly DateTime Base = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeZoneInfo Colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private static DateTime At(double hours) => Base.AddHours(hours);

    public static TheoryData<PeakCase> Cases()
    {
        var data = new TheoryData<PeakCase>();
        foreach (var c in PeakDemandCases.All)
        {
            data.Add(c);
        }

        return data;
    }

    private static List<DemandInterval> Intervals(PeakCase c) =>
        c.Allocations.Select(a => new DemandInterval(At(a.FromHour), At(a.ToHour), a.Quantity)).ToList();

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_sweep_finds_the_exact_peak(PeakCase c)
    {
        var intervals = Intervals(c);
        PeakDemand.Peak(intervals, At(c.WindowFrom), At(c.WindowTo)).Should().Be(c.Peak);
        PeakDemand.ConservativeSum(intervals, At(c.WindowFrom), At(c.WindowTo)).Should().Be(c.ConservativeSum);
    }

    [Fact]
    public void Most_cases_are_ones_where_the_conservative_sum_would_be_wrong()
    {
        PeakDemandCases.All.Count(c => c.Peak != c.ConservativeSum).Should().BeGreaterThanOrEqualTo(5);
    }

    [Fact]
    public void With_stock_10_a_request_of_4_fits_between_two_sequential_allocations_of_6()
    {
        var intervals = Intervals(PeakDemandCases.All.Single(c => c.Name == "sequential-6-and-6"));
        var peak = PeakDemand.Peak(intervals, At(10), At(12));
        (peak + 4 <= 10).Should().BeTrue("the exact peak is 6");
        (PeakDemand.ConservativeSum(intervals, At(10), At(12)) + 4 <= 10).Should().BeFalse("the conservative sum (12) would refuse it");
    }

    [Fact]
    public void The_profile_is_the_step_function_inside_the_window()
    {
        var profile = PeakDemand.Profile(
            [new DemandInterval(At(9), At(11), 2), new DemandInterval(At(10), At(12), 3), new DemandInterval(At(11), At(13), 4)],
            At(10), At(12));
        profile.Should().Equal(new DemandSegment(At(10), At(11), 5), new DemandSegment(At(11), At(12), 7));
    }

    [Fact]
    public void Neighbouring_segments_with_the_same_demand_merge_and_gaps_are_left_out()
    {
        var profile = PeakDemand.Profile(
            [new DemandInterval(At(1), At(2), 3), new DemandInterval(At(2), At(3), 3), new DemandInterval(At(4), At(5), 1)],
            At(0), At(6));
        profile.Should().Equal(new DemandSegment(At(1), At(3), 3), new DemandSegment(At(4), At(5), 1));
    }

    [Fact]
    public void Shortages_list_the_segments_over_capacity_and_the_allocations_in_them()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var shortages = PeakDemand.Shortages(
            [new DemandInterval(At(9), At(11), 6, a), new DemandInterval(At(10), At(12), 6, b), new DemandInterval(At(13), At(14), 2, c)],
            capacity: 8, At(0), At(24));
        shortages.Should().ContainSingle();
        var segment = shortages[0];
        (segment.From, segment.To, segment.Demand, segment.Capacity, segment.Shortfall).Should().Be((At(10), At(11), 12, 8, 4));
        segment.AllocationIds.Should().BeEquivalentTo([a, b]);
    }

    [Fact]
    public void Bad_intervals_are_rejected()
    {
        var act = () => PeakDemand.Peak([new DemandInterval(At(2), At(1), 1)], At(0), At(3));
        act.Should().Throw<ArgumentException>();
        var zero = () => PeakDemand.Peak([new DemandInterval(At(1), At(2), 0)], At(0), At(3));
        zero.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Cost_is_daily_rate_times_calendar_days_in_the_event_time_zone_times_quantity()
    {
        // 10:00–14:00 in Colombo (04:30–08:30 UTC) is one day.
        EquipmentCost.Estimate(2500m, 3, new DateTime(2027, 3, 1, 4, 30, 0, DateTimeKind.Utc), new DateTime(2027, 3, 1, 8, 30, 0, DateTimeKind.Utc), Colombo)
            .Should().Be(new EquipmentCostEstimate(7500m, 1, 3, 2500m));

        // 20:00 UTC on 1 March is 01:30 on 2 March in Colombo: a window 18:00–20:00 UTC touches 1 and 2 March there,
        // but only 1 March in London.
        var from = new DateTime(2027, 3, 1, 18, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2027, 3, 1, 20, 0, 0, DateTimeKind.Utc);
        EquipmentCost.Estimate(1000m, 1, from, to, Colombo).Days.Should().Be(2);
        EquipmentCost.Estimate(1000m, 1, from, to, London).Days.Should().Be(1);
    }

    [Fact]
    public void Any_part_of_a_day_counts_as_a_day_but_ending_at_local_midnight_does_not()
    {
        // Colombo midnight is 18:30 UTC the day before.
        var start = new DateTime(2027, 2, 28, 18, 30, 0, DateTimeKind.Utc); // 1 March 00:00 local
        EquipmentCost.Estimate(100m, 1, start, start.AddDays(2), Colombo).Days.Should().Be(2);
        EquipmentCost.Estimate(100m, 1, start, start.AddDays(2).AddMinutes(1), Colombo).Days.Should().Be(3);
        EquipmentCost.Estimate(100m, 2, start, start.AddMinutes(1), Colombo).Should().Be(new EquipmentCostEstimate(200m, 1, 2, 100m));
    }

    [Fact]
    public void Cost_rejects_non_utc_windows_and_bad_amounts()
    {
        var local = new DateTime(2027, 3, 1, 10, 0, 0, DateTimeKind.Local);
        ((Action)(() => EquipmentCost.Estimate(1m, 1, local, local.AddHours(1), Colombo))).Should().Throw<ArgumentException>();
        ((Action)(() => EquipmentCost.Estimate(-1m, 1, At(1), At(2), Colombo))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => EquipmentCost.Estimate(1m, 0, At(1), At(2), Colombo))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(MovementType.CheckOut, 3, 5, 0, 0, MovementError.None)]
    [InlineData(MovementType.CheckOut, 6, 5, 0, 0, MovementError.ExceedsAllocation)]
    [InlineData(MovementType.CheckOut, 2, 5, 4, 0, MovementError.ExceedsAllocation)]  // 4 out + 2 > 5
    [InlineData(MovementType.CheckOut, 2, 5, 4, 3, MovementError.None)]               // 1 out after 3 returned
    [InlineData(MovementType.Return, 2, 5, 2, 0, MovementError.None)]
    [InlineData(MovementType.Return, 3, 5, 2, 0, MovementError.NotCheckedOut)]
    [InlineData(MovementType.Lost, 1, 5, 0, 0, MovementError.NotCheckedOut)]
    [InlineData(MovementType.Damaged, 1, 5, 1, 0, MovementError.None)]
    public void Outstanding_units_stay_between_zero_and_the_allocated_quantity(
        MovementType type, int quantity, int allocated, int checkedOut, int returned, MovementError expected)
    {
        MovementRules.Check(type, quantity, allocated, new MovementTally(checkedOut, returned, 0, 0)).Should().Be(expected);
    }

    [Fact]
    public void The_tally_adds_movements_by_type()
    {
        var tally = new MovementTally(0, 0, 0, 0).With(MovementType.CheckOut, 5).With(MovementType.Return, 2)
            .With(MovementType.Damaged, 1).With(MovementType.Lost, 1);
        tally.Should().Be(new MovementTally(5, 2, 1, 1));
        tally.Outstanding.Should().Be(1);
    }

    [Theory]
    [InlineData(MovementType.CheckOut, EquipmentUnitStatus.Available, EquipmentUnitStatus.InUse)]
    [InlineData(MovementType.Return, EquipmentUnitStatus.InUse, EquipmentUnitStatus.Available)]
    [InlineData(MovementType.Damaged, EquipmentUnitStatus.InUse, EquipmentUnitStatus.Maintenance)]
    [InlineData(MovementType.Lost, EquipmentUnitStatus.InUse, EquipmentUnitStatus.Retired)]
    public void Movements_move_units_through_their_statuses(MovementType type, EquipmentUnitStatus from, EquipmentUnitStatus to)
    {
        MovementRules.UnitAfter(type, from).Should().Be(to);
    }

    [Theory]
    [InlineData(MovementType.CheckOut, EquipmentUnitStatus.InUse)]        // already out: no double check-out
    [InlineData(MovementType.CheckOut, EquipmentUnitStatus.Maintenance)]
    [InlineData(MovementType.CheckOut, EquipmentUnitStatus.Retired)]
    [InlineData(MovementType.Return, EquipmentUnitStatus.Available)]
    [InlineData(MovementType.Lost, EquipmentUnitStatus.Maintenance)]
    public void Movements_refuse_units_in_the_wrong_status(MovementType type, EquipmentUnitStatus from)
    {
        MovementRules.UnitAfter(type, from).Should().BeNull();
    }

    [Theory]
    [InlineData(EquipmentUnitStatus.Available, EquipmentUnitStatus.Maintenance, true)]
    [InlineData(EquipmentUnitStatus.Maintenance, EquipmentUnitStatus.Available, true)]
    [InlineData(EquipmentUnitStatus.Available, EquipmentUnitStatus.Retired, true)]
    [InlineData(EquipmentUnitStatus.Maintenance, EquipmentUnitStatus.Retired, true)]
    [InlineData(EquipmentUnitStatus.Available, EquipmentUnitStatus.Available, true)]
    [InlineData(EquipmentUnitStatus.Available, EquipmentUnitStatus.InUse, false)]
    [InlineData(EquipmentUnitStatus.InUse, EquipmentUnitStatus.Available, false)]
    [InlineData(EquipmentUnitStatus.InUse, EquipmentUnitStatus.Retired, false)]
    [InlineData(EquipmentUnitStatus.Retired, EquipmentUnitStatus.Available, false)]
    public void Staff_change_unit_status_by_hand_only_between_available_maintenance_and_retired(
        EquipmentUnitStatus from, EquipmentUnitStatus to, bool allowed)
    {
        MovementRules.CanChangeByHand(from, to).Should().Be(allowed);
    }

    [Fact]
    public void Only_available_and_in_use_units_count_towards_capacity()
    {
        Enum.GetValues<EquipmentUnitStatus>().Where(MovementRules.CountsTowardsCapacity)
            .Should().BeEquivalentTo([EquipmentUnitStatus.Available, EquipmentUnitStatus.InUse]);
    }

    [Fact]
    public void The_lock_order_sorts_ids_like_postgresql_and_drops_duplicates()
    {
        // PostgreSQL compares uuids byte by byte, which is the ordinal order of their canonical text.
        var ids = Enumerable.Range(0, 500).Select(_ => Guid.NewGuid())
            .Append(Guid.Parse("ffffffff-0000-0000-0000-000000000000"))
            .Append(Guid.Parse("00000000-ffff-0000-0000-000000000001"))
            .Append(Guid.Parse("80000000-0000-0000-0000-000000000000"))
            .Append(Guid.Parse("7fffffff-ffff-ffff-ffff-ffffffffffff"))
            .ToList();
        ids.Add(ids[0]);

        var sorted = LockOrder.Ascending(ids);
        sorted.Should().HaveCount(ids.Count - 1);
        sorted.Select(g => g.ToString()).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }
}
