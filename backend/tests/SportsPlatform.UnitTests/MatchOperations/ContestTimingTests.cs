using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>Starting soon and late (S11 D2): only a contest that hasn't started is either, and never both.</summary>
public sealed class ContestTimingTests
{
    private static readonly DateTimeOffset _start = new(2027, 2, 6, 11, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1801, false, false)]
    [InlineData(-1800, true, false)]
    [InlineData(-1, true, false)]
    [InlineData(0, false, false)]
    [InlineData(900, false, false)]
    [InlineData(901, false, true)]
    public void Its_planned_start_decides(int secondsAfterStart, bool soon, bool late) =>
        Of(ContestStatus.NotStarted, _start, _start.AddSeconds(secondsAfterStart)).ShouldBe((soon, late));

    [Fact]
    public void Another_status_or_no_date_is_neither()
    {
        foreach (var now in new[] { _start.AddMinutes(-5), _start.AddHours(1) })
        {
            foreach (var status in Enum.GetValues<ContestStatus>().Where(s => s != ContestStatus.NotStarted))
            {
                Of(status, _start, now).ShouldBe((false, false), status.ToString());
            }

            Of(ContestStatus.NotStarted, null, now).ShouldBe((false, false));
        }
    }

    private static (bool, bool) Of(ContestStatus status, DateTimeOffset? startsAt, DateTimeOffset now) =>
        (ContestTiming.IsStartingSoon(status, startsAt, now, TimeSpan.FromMinutes(30)), ContestTiming.IsLate(status, startsAt, now));
}
