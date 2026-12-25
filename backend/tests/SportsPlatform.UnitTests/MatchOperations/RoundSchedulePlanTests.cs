using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>The bulk plan's days and kick-offs (S10 D8).</summary>
public sealed class RoundSchedulePlanTests
{
    private static readonly DateOnly _firstDate = new(2027, 2, 6);
    private static readonly TimeOnly _early = new(14, 0);
    private static readonly TimeOnly _late = new(16, 30);
    private static readonly Guid _stadium = Guid.CreateVersion7();
    private static readonly Guid _meadow = Guid.CreateVersion7();
    private static readonly HashSet<TakenKickOff> _none = [];

    [Fact]
    public void Ten_rounds_every_seven_days_fall_on_ten_Saturdays()
    {
        var plan = Of([.. Enumerable.Range(1, 10).Select(round => Contest(round, 1, _stadium))]);

        plan.Select(p => p.Date).ShouldBe(Enumerable.Range(0, 10).Select(week => _firstDate.AddDays(7 * week)));
        plan.ShouldAllBe(p => p.Date.DayOfWeek == DayOfWeek.Saturday && p.Time == _early);
    }

    [Fact]
    public void The_first_round_asked_for_is_played_on_the_first_date()
    {
        var plan = RoundSchedulePlan.Of([Contest(6, 1, null), Contest(4, 1, null)], 4, _firstDate, 3, [_early], _none);

        plan.Select(p => p.Date).ShouldBe([_firstDate, _firstDate.AddDays(6)]);
    }

    [Fact]
    public void Contests_at_one_venue_take_the_kick_offs_in_sequence_order_and_share_the_last()
    {
        var contests = new[] { Contest(1, 4, _stadium), Contest(1, 3, _meadow), Contest(1, 2, _stadium), Contest(1, 1, _stadium) };

        var plan = Of(contests);

        plan.Select(p => (p.ContestId, p.VenueId, p.Time)).ShouldBe(
        [
            (contests[3].ContestId, _stadium, _early), (contests[2].ContestId, _stadium, _late),
            (contests[1].ContestId, _meadow, _early), (contests[0].ContestId, _stadium, _late),
        ]);
    }

    [Fact]
    public void Contests_without_a_venue_all_take_the_first_kick_off() =>
        Of([Contest(1, 1, null), Contest(1, 2, null), Contest(1, 3, null)]).ShouldAllBe(p => p.Time == _early && p.VenueId == null);

    [Fact]
    public void A_kick_off_taken_at_that_venue_that_day_is_skipped()
    {
        var contests = new[] { Contest(1, 1, _stadium), Contest(1, 2, _stadium), Contest(1, 3, _meadow), Contest(2, 1, _stadium) };

        var plan = Of(contests, new TakenKickOff(_stadium, _firstDate, _early));

        // The stadium's early kick-off is gone in round 1 only; the meadow keeps its own.
        plan.Select(p => p.Time).ShouldBe([_late, _late, _early, _early]);
    }

    [Fact]
    public void With_every_kick_off_taken_the_last_is_shared() =>
        Of([Contest(1, 1, _stadium)], new(_stadium, _firstDate, _early), new(_stadium, _firstDate, _late))
            .ShouldHaveSingleItem().Time.ShouldBe(_late);

    private static ContestToPlan Contest(int round, int sequence, Guid? venue) => new(Guid.CreateVersion7(), round, sequence, venue);

    private static IReadOnlyList<PlannedKickOff> Of(IReadOnlyList<ContestToPlan> contests, params TakenKickOff[] taken) =>
        RoundSchedulePlan.Of(contests, 1, _firstDate, 7, [_early, _late], taken.ToHashSet());
}
