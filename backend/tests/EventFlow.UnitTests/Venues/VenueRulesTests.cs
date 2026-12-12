using EventFlow.Domain.Venues;
using FluentAssertions;

namespace EventFlow.UnitTests.Venues;

/// <summary>Venue pricing, time-window rules and the Q8 management rule (pure Domain code).</summary>
public class VenueRulesTests
{
    private static readonly TimeZoneInfo Colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private static DateTime Utc(int y, int mo, int d, int h = 0, int mi = 0) => new(y, mo, d, h, mi, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(90, 2)]      // 1.5 h → 2
    [InlineData(180, 3)]     // exactly 3 h
    [InlineData(181, 4)]     // a minute over → 4
    [InlineData(1, 1)]
    [InlineData(1440, 24)]
    public void Hours_are_rounded_up_to_the_next_full_hour(int minutes, int hours)
    {
        var from = Utc(2027, 1, 10, 8);
        VenuePricing.Hours(from, from.AddMinutes(minutes)).Should().Be(hours);
    }

    [Fact]
    public void One_tick_past_an_hour_counts_as_another_hour()
    {
        var from = Utc(2027, 1, 10, 8);
        VenuePricing.Hours(from, from.AddHours(3).AddTicks(1)).Should().Be(4);
    }

    [Fact]
    public void The_hourly_price_wins_when_it_is_cheaper_or_equal_or_there_is_no_daily_rate()
    {
        var from = Utc(2027, 1, 10, 4, 30); // 10:00 in Colombo
        VenuePricing.Estimate(1000m, 5000m, from, from.AddHours(3), Colombo)
            .Should().Be(new VenuePrice(3000m, 3, 1, PricingBasis.Hourly));
        VenuePricing.Estimate(1000m, 5000m, from, from.AddHours(5), Colombo)
            .Should().Be(new VenuePrice(5000m, 5, 1, PricingBasis.Hourly), "a tie uses the hourly price");
        VenuePricing.Estimate(1000m, null, from, from.AddHours(10), Colombo)
            .Should().Be(new VenuePrice(10000m, 10, 1, PricingBasis.Hourly));
    }

    [Fact]
    public void The_daily_price_wins_when_it_is_cheaper()
    {
        var from = Utc(2027, 1, 10, 4, 30);
        VenuePricing.Estimate(1000m, 5000m, from, from.AddHours(10), Colombo)
            .Should().Be(new VenuePrice(5000m, 10, 1, PricingBasis.Daily));
        // 72 hours from 10:00 end at 10:00 three days later: four calendar days are touched.
        VenuePricing.Estimate(1500.50m, 9999.99m, from, from.AddDays(3), Colombo)
            .Should().Be(new VenuePrice(39999.96m, 72, 4, PricingBasis.Daily));
    }

    [Fact]
    public void Calendar_days_are_counted_in_the_venue_time_zone()
    {
        // 17:00–20:00 UTC is 22:30–01:30 in Colombo (UTC+05:30): two local dates, one UTC date.
        var from = Utc(2027, 1, 10, 17);
        VenuePricing.CalendarDays(from, from.AddHours(3), Colombo).Should().Be(2);
        VenuePricing.CalendarDays(from, from.AddHours(3), TimeZoneInfo.Utc).Should().Be(1);
        VenuePricing.Estimate(1000m, 1200m, from, from.AddHours(3), Colombo)
            .Should().Be(new VenuePrice(2400m, 3, 2, PricingBasis.Daily));
    }

    [Fact]
    public void A_window_ending_exactly_at_local_midnight_does_not_touch_the_next_day()
    {
        var from = Utc(2027, 1, 10, 4, 30);  // 10:00 Colombo
        var to = Utc(2027, 1, 10, 18, 30);   // 00:00 Colombo, next day
        VenuePricing.CalendarDays(from, to, Colombo).Should().Be(1);
        VenuePricing.CalendarDays(from, to.AddMinutes(1), Colombo).Should().Be(2);
    }

    [Fact]
    public void Daylight_saving_changes_count_the_hours_that_actually_pass()
    {
        // London springs forward on 28 March 2027: local midnight to midnight is 23 hours, one calendar day.
        var springFrom = Utc(2027, 3, 28, 0);   // 00:00 GMT
        var springTo = Utc(2027, 3, 28, 23);    // 00:00 BST on the 29th
        VenuePricing.Estimate(100m, null, springFrom, springTo, London).Should().Be(new VenuePrice(2300m, 23, 1, PricingBasis.Hourly));

        // ... and falls back on 31 October 2027: 25 hours, one calendar day.
        var fallFrom = Utc(2027, 10, 30, 23);   // 00:00 BST on the 31st
        var fallTo = Utc(2027, 11, 1, 0);       // 00:00 GMT on 1 November
        VenuePricing.Estimate(100m, 2000m, fallFrom, fallTo, London).Should().Be(new VenuePrice(2000m, 25, 1, PricingBasis.Daily));

        // Colombo has no DST: 24 hours are one calendar day all year.
        var colombo = Utc(2027, 3, 27, 18, 30);
        VenuePricing.Estimate(100m, null, colombo, colombo.AddHours(24), Colombo).Should().Be(new VenuePrice(2400m, 24, 1, PricingBasis.Hourly));
    }

    [Fact]
    public void Pricing_rejects_local_times_empty_windows_and_negative_rates()
    {
        var from = Utc(2027, 1, 10, 8);
        var local = DateTime.SpecifyKind(from, DateTimeKind.Local);
        FluentActions.Invoking(() => VenuePricing.Estimate(1m, null, local, from.AddHours(1), Colombo)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => VenuePricing.Estimate(1m, null, from, from, Colombo)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => VenuePricing.Estimate(-1m, null, from, from.AddHours(1), Colombo)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Window_validation_checks_order_length_kind_and_past()
    {
        var now = Utc(2027, 1, 1, 12);
        VenueWindows.Validate(now.AddHours(1), now.AddHours(2), VenueWindows.MaxReservation, now).Should().BeNull();
        VenueWindows.Validate(now.AddHours(2), now.AddHours(1), VenueWindows.MaxReservation).Should().Contain("after");
        VenueWindows.Validate(now, now, VenueWindows.MaxReservation).Should().Contain("after");
        VenueWindows.Validate(now, now.AddDays(32), VenueWindows.MaxReservation).Should().Contain("31 days");
        VenueWindows.Validate(now, now.AddDays(92), VenueWindows.MaxAvailability).Should().BeNull();
        VenueWindows.Validate(now, now.AddDays(92).AddTicks(1), VenueWindows.MaxAvailability).Should().Contain("92 days");
        VenueWindows.Validate(now.AddHours(-1), now.AddHours(1), VenueWindows.MaxReservation, now).Should().Contain("past");
        VenueWindows.Validate(DateTime.SpecifyKind(now, DateTimeKind.Unspecified), now.AddHours(1), VenueWindows.MaxSearch).Should().Contain("UTC");
    }

    [Fact]
    public void A_reservation_window_must_cover_the_event()
    {
        var start = Utc(2027, 1, 1, 10);
        var end = Utc(2027, 1, 1, 14);
        VenueWindows.Covers(start, end, start, end).Should().BeTrue();
        VenueWindows.Covers(start.AddHours(-1), end.AddHours(1), start, end).Should().BeTrue();
        VenueWindows.Covers(start.AddMinutes(1), end, start, end).Should().BeFalse();
        VenueWindows.Covers(start, end.AddMinutes(-1), start, end).Should().BeFalse();
    }

    [Fact]
    public void Venue_management_follows_the_Q8_rule()
    {
        var me = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();

        VenueManagementRule.CanManage(me, me, isSystemAdministrator: false, hasPermission: true).Should().BeTrue("assigned to me");
        VenueManagementRule.CanManage(null, me, false, true).Should().BeTrue("unassigned venues are open to every venue manager");
        VenueManagementRule.CanManage(someoneElse, me, false, true).Should().BeFalse("assigned to someone else");
        VenueManagementRule.CanManage(me, me, false, false).Should().BeFalse("the permission is still needed");
        VenueManagementRule.CanManage(null, me, false, false).Should().BeFalse();
        VenueManagementRule.CanManage(someoneElse, me, true, false).Should().BeTrue("a system administrator manages every venue");
    }
}
