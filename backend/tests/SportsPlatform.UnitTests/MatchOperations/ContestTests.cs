using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Features.Contests.StartContest;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Sports;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A contest's two origins (S10 D4, D7): generated from a pairing, or added by hand between two entrants.</summary>
public sealed class ContestTests
{
    private static readonly PlannedSide _swifts = new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);
    private static readonly PlannedSide _kestrels = new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);
    private static readonly PlannedSide _winner = new(ParticipantKind.WinnerOf, null, null, "SEMI_FINALS_1");

    private static readonly DateTimeOffset _now = new(2027, 2, 6, 11, 2, 0, TimeSpan.Zero);

    [Fact]
    public void A_contest_added_by_hand_is_an_undated_draft_of_no_pairing()
    {
        var contest = Add(Planned(null, _swifts, _kestrels));

        (contest.Source, contest.PairingId, contest.PairingCode, contest.Publication, contest.Status, contest.StartsAt)
            .ShouldBe((ContestSource.Manual, null, null, FixturePublication.Draft, ContestStatus.NotStarted, null));
        contest.Participants.Select(p => (p.Side, p.RegistrationId))
            .ShouldBe([(ContestSide.Home, _swifts.RegistrationId), (ContestSide.Away, _kestrels.RegistrationId)]);
    }

    [Fact]
    public void A_contest_added_by_hand_needs_two_different_entrants_and_no_pairing()
    {
        Should.Throw<ArgumentException>(() => Add(Planned(null, _swifts, _swifts)));
        Should.Throw<ArgumentException>(() => Add(Planned(null, _swifts, _winner)));
        Should.Throw<ArgumentException>(() => Add(Planned(Guid.CreateVersion7(), _swifts, _kestrels)));
    }

    [Fact]
    public void A_generated_contest_needs_a_pairing() =>
        Should.Throw<ArgumentException>(() => Contest.Generate(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_11", Guid.CreateVersion7(), Planned(null, _swifts, _kestrels)));

    [Fact]
    public void Publishing_keeps_the_draft_s_schedule_as_version_1_and_happens_once()
    {
        var (contest, venue, now) = (Add(Planned(null, _swifts, _kestrels)), Guid.CreateVersion7(), new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        Should.Throw<InvalidOperationException>(() => contest.Publish(SystemActor.Instance, now));

        contest.ScheduleDraft(ContestSchedule.At(new DateOnly(2027, 2, 6), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105)), venue);
        contest.Publish(SystemActor.Instance, now);

        (contest.Publication, contest.Status, contest.PublishedAt, contest.ScheduleVersion)
            .ShouldBe((FixturePublication.Published, ContestStatus.NotStarted, now, 1));
        var version = contest.ScheduleVersions.ShouldHaveSingleItem();
        (version.ContestId, version.Version, version.StartsAt, version.PlannedEndAt, version.LocalDate, version.TimeZone, version.VenueId)
            .ShouldBe((contest.Id, 1, contest.StartsAt!.Value, contest.PlannedEndAt!.Value, new DateOnly(2027, 2, 6), "Africa/Kampala", venue));
        (version.Reason, version.PublicNote, version.ActorKind, version.OccurredAt).ShouldBe((null, null, ActorKind.System, now));
        Should.Throw<InvalidOperationException>(() => contest.Publish(SystemActor.Instance, now));
    }

    [Fact]
    public void Rescheduling_adds_the_next_version_and_needs_a_published_contest_and_a_change()
    {
        static ContestSchedule On(int day) => ContestSchedule.At(new DateOnly(2027, 2, day), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105))!;
        var (contest, venue, now) = (Add(Planned(null, _swifts, _kestrels)), Guid.CreateVersion7(), new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        contest.ScheduleDraft(On(6), null);
        Should.Throw<InvalidOperationException>(() => contest.Reschedule(On(7), null, "Rain", null, SystemActor.Instance, now));
        contest.Publish(SystemActor.Instance, now);
        Should.Throw<ArgumentException>(() => contest.Reschedule(On(6), null, "Rain", null, SystemActor.Instance, now));

        contest.Reschedule(On(7), venue, " Rain ", " ", SystemActor.Instance, now);

        (contest.ScheduleVersion, contest.VenueId, contest.LocalDate, contest.Status).ShouldBe((2, venue, new DateOnly(2027, 2, 7), ContestStatus.NotStarted));
        contest.ScheduleVersions.Select(v => (v.Version, v.LocalDate, v.VenueId, v.Reason, v.PublicNote)).ShouldBe(
            [(1, new DateOnly(2027, 2, 6), null, null, null), (2, new DateOnly(2027, 2, 7), venue, "Rain", null)]);
        contest.DomainEvents.ShouldHaveSingleItem().ShouldBe(
            new ContestMoved(contest.Id, contest.CompetitionId, contest.EditionId, 2, On(6).StartsAt, null, On(7).StartsAt, venue, now));
    }

    [Fact]
    public void A_contest_is_postponed_put_back_on_from_its_last_version_and_cancelled_for_good()
    {
        var schedule = ContestSchedule.At(new DateOnly(2027, 2, 6), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105))!;
        var (contest, venue, now) = (Add(Planned(null, _swifts, _kestrels)), Guid.CreateVersion7(), new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        contest.ScheduleDraft(schedule, venue);
        Should.Throw<InvalidOperationException>(() => contest.Postpone("Rain", null, SystemActor.Instance, now));
        Should.Throw<InvalidOperationException>(() => contest.Cancel("Rain", null, SystemActor.Instance, now));
        contest.Publish(SystemActor.Instance, now);

        contest.Postpone(" Rain ", " ", SystemActor.Instance, now);
        (contest.Status, contest.StartsAt, contest.LocalDate, contest.VenueId, contest.ScheduleVersion).ShouldBe((ContestStatus.Postponed, null, null, venue, 1));
        Should.Throw<InvalidOperationException>(() => contest.Postpone("Rain", null, SystemActor.Instance, now));

        contest.Reschedule(schedule, venue, "Dry", null, SystemActor.Instance, now);
        (contest.Status, contest.StartsAt, contest.ScheduleVersion).ShouldBe((ContestStatus.NotStarted, schedule.StartsAt, 2));

        contest.Cancel("Agreed", "Off", SystemActor.Instance, now);
        Should.Throw<InvalidOperationException>(() => contest.Reschedule(schedule, null, "Dry", null, SystemActor.Instance, now));
        contest.StatusChanges.Select(c => (c.FromStatus, c.ToStatus, c.Reason, c.PublicNote)).ShouldBe(
        [
            (ContestStatus.NotStarted, ContestStatus.Postponed, "Rain", null),
            (ContestStatus.Postponed, ContestStatus.NotStarted, "Dry", null),
            (ContestStatus.NotStarted, ContestStatus.Cancelled, "Agreed", "Off"),
        ]);
        contest.DomainEvents.OfType<ContestStatusMoved>().Count().ShouldBe(3);
        contest.DomainEvents.OfType<ContestMoved>().ShouldHaveSingleItem().OldStartsAt.ShouldBe(schedule.StartsAt);
    }

    // docs/domain/state-machines.md, contest status; closing and what follows a result come with S13.
    [Fact]
    public void A_contest_moves_only_as_its_status_allows()
    {
        (ContestStatus From, ContestStatus To)[] allowed =
        [
            (ContestStatus.NotStarted, ContestStatus.Live), (ContestStatus.Delayed, ContestStatus.Live),
            (ContestStatus.NotStarted, ContestStatus.Delayed),
            (ContestStatus.NotStarted, ContestStatus.Postponed), (ContestStatus.Delayed, ContestStatus.Postponed),
            (ContestStatus.NotStarted, ContestStatus.Cancelled), (ContestStatus.Delayed, ContestStatus.Cancelled), (ContestStatus.Postponed, ContestStatus.Cancelled),
            (ContestStatus.Live, ContestStatus.Interrupted), (ContestStatus.Interrupted, ContestStatus.Suspended),
            (ContestStatus.Interrupted, ContestStatus.Live), (ContestStatus.Suspended, ContestStatus.Live),
            (ContestStatus.Live, ContestStatus.Ended), (ContestStatus.Ended, ContestStatus.Live),
            (ContestStatus.Live, ContestStatus.Abandoned), (ContestStatus.Interrupted, ContestStatus.Abandoned), (ContestStatus.Suspended, ContestStatus.Abandoned),
        ];
        var statuses = Enum.GetValues<ContestStatus>();

        (from f in statuses from t in statuses where In(f).CanChangeTo(t) select (f, t)).ShouldBe(allowed, ignoreOrder: true);
        statuses.Where(s => In(s).CanStart).ShouldBe([ContestStatus.NotStarted, ContestStatus.Delayed], ignoreOrder: true);
        statuses.Where(s => In(s).CanResume).ShouldBe([ContestStatus.Interrupted, ContestStatus.Suspended], ignoreOrder: true);
        statuses.Where(s => In(s).CanReopen).ShouldBe([ContestStatus.Ended]);
        In(ContestStatus.Ended, started: false).CanReopen.ShouldBeFalse("a past contest entered by hand was never played here");
        Add(Planned(null, _swifts, _kestrels)).CanStart.ShouldBeFalse("a draft doesn't start");
        foreach (var status in statuses.Except([ContestStatus.NotStarted, ContestStatus.Delayed]))
        {
            Should.Throw<InvalidOperationException>(() => In(status).Start(1, CoverageLevel.Basic, SystemActor.Instance, _now));
        }

        // Three moves lead to LIVE, each from its own statuses.
        Should.Throw<InvalidOperationException>(() => In(ContestStatus.Ended).Resume(SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => In(ContestStatus.NotStarted).Resume(SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => In(ContestStatus.Suspended).Reopen("Ended by mistake", null, SystemActor.Instance, _now));
    }

    [Fact]
    public void A_contest_ended_by_mistake_goes_on_as_it_was_started_and_ends_again()
    {
        var contest = Published();
        contest.Delay(" Late bus ", " Starts late ", SystemActor.Instance, _now);
        contest.Start(2, CoverageLevel.Standard, SystemActor.Instance, _now);
        contest.Interrupt("Lightning", null, SystemActor.Instance, _now.AddMinutes(10));
        contest.Suspend("More lightning", null, SystemActor.Instance, _now.AddMinutes(20));
        contest.Resume(SystemActor.Instance, _now.AddMinutes(60));
        contest.End(SystemActor.Instance, _now.AddMinutes(90));
        contest.EndedAt.ShouldBe(_now.AddMinutes(90));
        Should.Throw<ArgumentException>(() => contest.Reopen(" ", null, SystemActor.Instance, _now));

        contest.Reopen("Ended by mistake", null, SystemActor.Instance, _now.AddMinutes(91));
        (contest.Status, contest.StartedAt, contest.EndedAt, contest.RulesVersion, contest.Coverage)
            .ShouldBe((ContestStatus.Live, _now, null, 2, CoverageLevel.Standard));

        // By another server's clock, behind the one that started it.
        contest.End(SystemActor.Instance, _now.AddSeconds(-1));
        contest.EndedAt.ShouldBe(_now);
        contest.StatusChanges.Select(c => (c.ToStatus, c.Reason, c.PublicNote)).ShouldBe(
        [
            (ContestStatus.Delayed, "Late bus", "Starts late"), (ContestStatus.Live, null, null), (ContestStatus.Interrupted, "Lightning", null),
            (ContestStatus.Suspended, "More lightning", null), (ContestStatus.Live, null, null), (ContestStatus.Ended, null, null),
            (ContestStatus.Live, "Ended by mistake", null), (ContestStatus.Ended, null, null),
        ]);
        contest.DomainEvents.OfType<ContestStatusMoved>().Count().ShouldBe(8);
    }

    [Fact]
    public void A_start_fixes_the_rules_and_the_coverage_and_an_abandoned_contest_keeps_them()
    {
        var contest = Published();
        contest.Start(2, CoverageLevel.Standard, SystemActor.Instance, _now);
        (contest.Status, contest.StartedAt, contest.EndedAt, contest.RulesVersion, contest.Coverage)
            .ShouldBe((ContestStatus.Live, _now, null, 2, CoverageLevel.Standard));
        Should.Throw<ArgumentException>(() => contest.Abandon(" ", null, SystemActor.Instance, _now));

        contest.Abandon(" Lightning ", " Bad weather ", SystemActor.Instance, _now.AddHours(1));

        (contest.Status, contest.StartedAt, contest.EndedAt, contest.RulesVersion).ShouldBe((ContestStatus.Abandoned, _now, null, 2));
        contest.StatusChanges.Select(c => (c.FromStatus, c.ToStatus, c.Reason, c.PublicNote)).ShouldBe(
            [(ContestStatus.NotStarted, ContestStatus.Live, null, null), (ContestStatus.Live, ContestStatus.Abandoned, "Lightning", "Bad weather")]);
        contest.DomainEvents.OfType<ContestStatusMoved>().Select(e => (e.From, e.To)).ShouldBe(
            [(ContestStatus.NotStarted, ContestStatus.Live), (ContestStatus.Live, ContestStatus.Abandoned)]);
    }

    // Its day begins at midnight where it is played, 21:00 UTC the evening before.
    [Theory]
    [InlineData(5, 20, true)]
    [InlineData(5, 21, false)]
    [InlineData(9, 8, false)]
    public void Its_day_is_the_one_at_the_ground(int day, int hour, bool before) =>
        Published().IsBeforeItsDay(new DateTimeOffset(2027, 2, day, hour, 59, 0, TimeSpan.Zero)).ShouldBe(before);

    [Theory]
    [InlineData(CoverageLevel.Detailed, 2, CoverageLevel.Detailed)]
    [InlineData(CoverageLevel.Detailed, 1, CoverageLevel.Basic)]
    [InlineData(CoverageLevel.Standard, 0, CoverageLevel.Basic)]
    [InlineData(CoverageLevel.Basic, 2, CoverageLevel.Basic)]
    [InlineData(CoverageLevel.ResultOnly, 0, CoverageLevel.ResultOnly)]
    public void Coverage_is_the_rules_own_unless_it_needs_a_lineup_that_is_missing(CoverageLevel byRules, int lineups, CoverageLevel expected) =>
        StartContestHandler.CoverageOf(byRules, lineups).ShouldBe(expected);

    private static Contest Published()
    {
        var contest = Add(Planned(null, _swifts, _kestrels));
        contest.ScheduleDraft(ContestSchedule.At(new DateOnly(2027, 2, 6), new TimeOnly(14, 0), "Africa/Kampala", TimeSpan.FromMinutes(105)), null);
        contest.Publish(SystemActor.Instance, new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero));
        return contest;
    }

    // Some statuses have no move that leads there yet. One that has started has its start, unless it was entered by hand.
    private static Contest In(ContestStatus status, bool started = true)
    {
        var contest = Published();
        typeof(Contest).GetProperty(nameof(Contest.Status))!.SetValue(contest, status);
        if (started && contest.HasStarted)
        {
            typeof(Contest).GetProperty(nameof(Contest.StartedAt))!.SetValue(contest, _now);
        }

        return contest;
    }

    private static Contest Add(PlannedContest planned) =>
        Contest.AddByHand(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_11", Guid.CreateVersion7(), planned);

    private static PlannedContest Planned(Guid? pairing, PlannedSide home, PlannedSide away) =>
        new(Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 1, "ROUND_1", pairing, pairing is null ? null : "ROUND_1_1", 4, home, away);
}
