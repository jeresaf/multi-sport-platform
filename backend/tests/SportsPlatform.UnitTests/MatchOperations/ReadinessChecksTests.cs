using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Lineups;
using SportsPlatform.Modules.MatchOperations.Features.Contests.Readiness;
using SportsPlatform.Modules.Registry.Contracts.Venues;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;
using static SportsPlatform.Modules.MatchOperations.Domain.ContestCheck;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>Whether a contest is ready to start (S11 D10, D11), and the rules it is judged by (D6).</summary>
public sealed class ReadinessChecksTests
{
    private static readonly DateTimeOffset _now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private static readonly ReadinessFacts _ready = new(
        EditionState.InProgress,
        Rules(ReadinessCheck.VenueSet, ReadinessCheck.LineupsApproved, ReadinessCheck.OfficialsMinimum),
        [Side(ContestSide.Home), Side(ContestSide.Away)],
        new Dictionary<string, int> { ["REFEREE"] = 1, ["UMPIRE"] = 3 },
        VenueStatus.Active,
        new Dictionary<ContestCheck, ContestReadinessOverride>());

    [Fact]
    public void The_rules_choose_the_checks_but_the_sides_and_the_edition_are_always_looked_at()
    {
        var all = ReadinessChecks.Judge(_ready);
        all.Select(c => (c.Check, c.Status, c.Overridable)).ShouldBe(
        [
            (ParticipantsConfirmed, ContestCheckStatus.Passed, false), (EditionInProgress, ContestCheckStatus.Passed, false),
            (LineupsApproved, ContestCheckStatus.Passed, true), (OfficialsMinimum, ContestCheckStatus.Passed, true),
            (VenueSet, ContestCheckStatus.Passed, true),
        ]);
        all.ShouldAllBe(c => c.Problems.Count == 0 && c.Override == null);
        ContestReadinessResponse.Of(all).Ready.ShouldBeTrue();

        ReadinessChecks.Judge(_ready with { Rules = Rules(), Venue = null }).Select(c => c.Check).ShouldBe([ParticipantsConfirmed, EditionInProgress]);
    }

    [Fact]
    public void A_side_not_known_or_no_longer_an_entrant_fails()
    {
        var facts = _ready with { Sides = [Side(ContestSide.Home) with { Decided = false, Entrant = false }, Side(ContestSide.Away) with { Entrant = false }] };

        ProblemsOf(facts, ParticipantsConfirmed).ShouldBe(
            [new(ReadinessProblemCode.SideUndecided, ContestSide.Home), new(ReadinessProblemCode.EntrantRemoved, ContestSide.Away)]);
    }

    [Theory]
    [InlineData(EditionState.RegistrationClosed)]
    [InlineData(EditionState.Cancelled)]
    public void An_edition_that_isn_t_running_fails(EditionState state) =>
        ProblemsOf(_ready with { Edition = state }, EditionInProgress).ShouldBe([new(ReadinessProblemCode.EditionNotInProgress)]);

    [Theory]
    [InlineData(null, ReadinessProblemCode.LineupMissing)]
    [InlineData(LineupStatus.Draft, ReadinessProblemCode.LineupNotApproved)]
    [InlineData(LineupStatus.Submitted, ReadinessProblemCode.LineupNotApproved)]
    public void A_side_without_an_approved_lineup_fails(LineupStatus? lineup, ReadinessProblemCode code) =>
        ProblemsOf(_ready with { Sides = [Side(ContestSide.Home), Side(ContestSide.Away) with { Lineup = lineup }] }, LineupsApproved)
            .ShouldBe([new(code, ContestSide.Away)]);

    [Fact]
    public void An_approved_lineup_no_longer_valid_fails_with_its_problems()
    {
        IReadOnlyList<LineupProblem> problems = [new("LINEUP_PLAYER_INELIGIBLE", "starters[0].personId")];

        ProblemsOf(_ready with { Sides = [Side(ContestSide.Home) with { LineupProblems = problems }, Side(ContestSide.Away)] }, LineupsApproved)
            .ShouldBe([new(ReadinessProblemCode.LineupInvalid, ContestSide.Home, LineupProblems: problems)]);
    }

    [Fact]
    public void Officials_are_counted_role_by_role() =>
        ProblemsOf(_ready with { Officials = new Dictionary<string, int> { ["UMPIRE"] = 1, ["SCORER"] = 5 } }, OfficialsMinimum).ShouldBe(
        [
            new(ReadinessProblemCode.OfficialsTooFew, Role: "REFEREE", Count: 0, Min: 1),
            new(ReadinessProblemCode.OfficialsTooFew, Role: "UMPIRE", Count: 1, Min: 2),
        ]);

    [Theory]
    [InlineData(null, ReadinessProblemCode.VenueMissing)]
    [InlineData(VenueStatus.Closed, ReadinessProblemCode.VenueClosed)]
    [InlineData(VenueStatus.Archived, ReadinessProblemCode.VenueClosed)]
    [InlineData(VenueStatus.TemporarilyUnavailable, null)]
    public void A_venue_must_be_set_and_neither_closed_nor_archived(VenueStatus? venue, ReadinessProblemCode? code) =>
        ProblemsOf(_ready with { Venue = venue }, VenueSet).Select(p => (ReadinessProblemCode?)p.Code).ShouldBe(code is null ? [] : [code]);

    [Fact]
    public void An_override_counts_while_its_check_fails_and_shows_when_it_passes()
    {
        var given = ContestReadinessOverride.Create(Published(), VenueSet, " Confirmed by phone ", SystemActor.Instance, _now);
        var facts = _ready with { Venue = null, Overrides = new Dictionary<ContestCheck, ContestReadinessOverride> { [VenueSet] = given } };

        var checks = ReadinessChecks.Judge(facts);
        (checks[4].Status, checks[4].Problems.Count, checks[4].Override!.Reason).ShouldBe((ContestCheckStatus.Overridden, 1, "Confirmed by phone"));
        ContestReadinessResponse.Of(checks).Ready.ShouldBeTrue();
        ContestReadinessResponse.Of(ReadinessChecks.Judge(facts with { Officials = new Dictionary<string, int>() })).Ready.ShouldBeFalse();
        var passed = ReadinessChecks.Judge(facts with { Venue = VenueStatus.Active })[4];
        (passed.Status, passed.Override).ShouldBe((ContestCheckStatus.Passed, checks[4].Override));
    }

    [Fact]
    public void An_override_is_for_the_current_schedule_of_a_contest_still_to_start_and_never_for_its_sides_or_edition()
    {
        var contest = Published();
        ContestReadinessOverride.Create(contest, LineupsApproved, "Agreed", SystemActor.Instance, _now).ScheduleVersion.ShouldBe(1);
        foreach (var check in new[] { ParticipantsConfirmed, EditionInProgress })
        {
            Should.Throw<InvalidOperationException>(() => ContestReadinessOverride.Create(contest, check, "Agreed", SystemActor.Instance, _now));
        }

        contest.Cancel("Both clubs agreed", null, SystemActor.Instance, _now);
        Should.Throw<InvalidOperationException>(() => ContestReadinessOverride.Create(contest, VenueSet, "Agreed", SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => ContestReadinessOverride.Create(New(), VenueSet, "Agreed", SystemActor.Instance, _now));
    }

    [Fact]
    public void The_rules_are_those_at_the_planned_start_or_now_once_that_has_passed()
    {
        var contest = Published();
        var start = contest.StartsAt!.Value;
        EditionRulesView[] versions = [new(1, null!, _now), new(2, null!, start.AddMinutes(-1)), new(3, null!, start.AddMinutes(10))];

        VersionAt(start.AddDays(-1)).ShouldBe(2);
        VersionAt(start.AddMinutes(9)).ShouldBe(2);
        VersionAt(start.AddMinutes(10)).ShouldBe(3);
        ContestRulesVersion.For(versions, New(), _now).Version.ShouldBe(3, "without a schedule, the current one");
        ContestRulesVersion.For([new(1, null!, start.AddDays(1))], contest, _now).Version.ShouldBe(1);
        contest.Cancel("Both clubs agreed", null, SystemActor.Instance, _now);
        VersionAt(start.AddDays(1)).ShouldBe(2, "not to start any more");

        var started = Published();
        started.Start(1, CoverageLevel.Basic, SystemActor.Instance, start);
        ContestRulesVersion.For(versions, started, start.AddDays(1)).Version.ShouldBe(1, "the one it started under");

        int VersionAt(DateTimeOffset now) => ContestRulesVersion.For(versions, contest, now).Version;
    }

    private static IReadOnlyList<ReadinessProblem> ProblemsOf(ReadinessFacts facts, ContestCheck check)
    {
        var checks = ReadinessChecks.Judge(facts);
        checks.Where(c => c.Check != check).ShouldAllBe(c => c.Status == ContestCheckStatus.Passed);
        var judged = checks.Single(c => c.Check == check);
        judged.Status.ShouldBe(judged.Problems.Count == 0 ? ContestCheckStatus.Passed : ContestCheckStatus.Failed);
        return judged.Problems;
    }

    private static ReadinessSide Side(ContestSide side) => new(side, Decided: true, Entrant: true, LineupStatus.Approved, []);

    private static RulesetOperations Rules(params ReadinessCheck[] checks) =>
        new(checks, new Dictionary<string, int> { ["UMPIRE"] = 2, ["REFEREE"] = 1 }, 10, 30);

    private static Contest New() => Contest.AddByHand(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_11", Guid.CreateVersion7(),
        new PlannedContest(Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 1, "ROUND_1", null, null, 4, Entrant(), Entrant()));

    private static PlannedSide Entrant() => new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);

    private static Contest Published()
    {
        var contest = New();
        contest.ScheduleDraft(ContestSchedule.At(new DateOnly(2027, 2, 6), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105)), null);
        contest.Publish(SystemActor.Instance, _now);
        return contest;
    }
}
