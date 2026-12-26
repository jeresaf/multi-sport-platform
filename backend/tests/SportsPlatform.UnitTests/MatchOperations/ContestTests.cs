using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A contest's two origins (S10 D4, D7): generated from a pairing, or added by hand between two entrants.</summary>
public sealed class ContestTests
{
    private static readonly PlannedSide _swifts = new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);
    private static readonly PlannedSide _kestrels = new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null);
    private static readonly PlannedSide _winner = new(ParticipantKind.WinnerOf, null, null, "SEMI_FINALS_1");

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

    private static Contest Add(PlannedContest planned) =>
        Contest.AddByHand(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_11", Guid.CreateVersion7(), planned);

    private static PlannedContest Planned(Guid? pairing, PlannedSide home, PlannedSide away) =>
        new(Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 1, "ROUND_1", pairing, pairing is null ? null : "ROUND_1_1", 4, home, away);
}
