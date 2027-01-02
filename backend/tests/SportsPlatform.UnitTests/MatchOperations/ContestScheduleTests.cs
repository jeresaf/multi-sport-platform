using System.Globalization;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A local day and time as an instant (S10 D8), on the days the clocks change too: London in 2027.</summary>
public sealed class ContestScheduleTests
{
    private static readonly TimeSpan _duration = TimeSpan.FromMinutes(105);

    [Theory]
    [InlineData("Africa/Kampala", "2027-02-06", "14:00", "2027-02-06T11:00:00Z")]
    [InlineData("Africa/Kampala", "2027-02-06", "01:30", "2027-02-05T22:30:00Z")]
    [InlineData("Pacific/Auckland", "2027-01-10", "09:00", "2027-01-09T20:00:00Z")]
    [InlineData("Europe/London", "2027-03-27", "14:00", "2027-03-27T14:00:00Z")]
    [InlineData("Europe/London", "2027-03-28", "00:59", "2027-03-28T00:59:00Z")]
    [InlineData("Europe/London", "2027-03-28", "02:00", "2027-03-28T01:00:00Z")]
    [InlineData("Europe/London", "2027-03-28", "14:00", "2027-03-28T13:00:00Z")]
    // The clocks go back at 02:00: 01:30 comes twice, and the earlier is taken.
    [InlineData("Europe/London", "2027-10-31", "01:30", "2027-10-31T00:30:00Z")]
    [InlineData("Europe/London", "2027-10-31", "02:00", "2027-10-31T02:00:00Z")]
    [InlineData("Europe/London", "2027-10-31", "14:00", "2027-10-31T14:00:00Z")]
    public void A_local_time_is_the_right_instant(string timeZone, string date, string time, string instant)
    {
        var schedule = At(date, time, timeZone).ShouldNotBeNull();

        schedule.StartsAt.ShouldBe(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture));
        schedule.StartsAt.Offset.ShouldBe(TimeSpan.Zero);
        (schedule.TimeZone, schedule.LocalDate).ShouldBe((timeZone, DateOnly.Parse(date, CultureInfo.InvariantCulture)));
        schedule.PlannedEndAt.ShouldBe(schedule.StartsAt + _duration);
        ContestSchedule.LocalTimeOf(schedule.StartsAt, timeZone).ShouldBe(TimeOnly.Parse(time, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("01:00")]
    [InlineData("01:59")]
    public void A_time_the_clocks_skip_is_none(string time) => At("2027-03-28", time, "Europe/London").ShouldBeNull();

    // .NET's IsInvalidTime says these exist: the zones' rules change that year.
    [Theory]
    [InlineData("America/Vancouver", "2026-03-08")]
    [InlineData("America/Edmonton", "2026-03-08")]
    [InlineData("America/Inuvik", "2026-03-08")]
    public void A_skipped_time_is_none_in_a_zone_whose_rules_change(string timeZone, string date)
    {
        At(date, "02:00", timeZone).ShouldBeNull();
        At(date, "02:30", timeZone).ShouldBeNull();
        At(date, "03:00", timeZone).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    public void A_day_no_instant_can_be_stored_for_is_none(string date) => At(date, "00:30", "Africa/Kampala").ShouldBeNull();

    private static ContestSchedule? At(string date, string time, string timeZone) => ContestSchedule.At(
        DateOnly.Parse(date, CultureInfo.InvariantCulture), TimeOnly.Parse(time, CultureInfo.InvariantCulture), timeZone, _duration);
}
