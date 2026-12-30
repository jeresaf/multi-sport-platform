using System.Text.Json.Nodes;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A lineup (S11 D6, D8): who has one, that a save replaces the whole selection, and its moves with their history.</summary>
public sealed class ContestLineupTests
{
    private static readonly SelectedPlayer _john = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "1", "GK", ["WICKET_KEEPER", "CAPTAIN"]);
    private static readonly SelectedPlayer _brian = new(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, []);
    private static readonly SelectedStaff _charles = new(Guid.CreateVersion7(), "HEAD_COACH");

    private static readonly DateTimeOffset _now = new(2027, 2, 6, 9, 0, 0, TimeSpan.Zero);

    private static readonly PlannedContest _planned = new(
        Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 2, "FINAL", Guid.CreateVersion7(), "FINAL_1", 1,
        new(ParticipantKind.Entrant, Guid.CreateVersion7(), Guid.CreateVersion7(), null),
        new(ParticipantKind.WinnerOf, null, null, "SEMI_FINAL_2"));

    [Fact]
    public void A_save_replaces_the_selection_and_the_same_one_changes_nothing()
    {
        var lineup = Lineup();
        lineup.Status.ShouldBe(LineupStatus.Draft);

        lineup.Replace(new([_john], [_brian], [_charles])).ShouldBeTrue();
        lineup.Players.Select(p => (p.PersonId, p.Role, p.Sequence)).ShouldBe([(_john.PersonId, LineupRole.Starter, 1), (_brian.PersonId, LineupRole.Bench, 1)]);
        lineup.Players[0].SpecialRoles.ShouldBe(["CAPTAIN", "WICKET_KEEPER"]);
        var kept = lineup.Players[0].Id;

        lineup.Replace(new([_john with { SpecialRoles = ["CAPTAIN", "WICKET_KEEPER"] }], [_brian], [_charles])).ShouldBeFalse();
        lineup.Players[0].Id.ShouldBe(kept);

        lineup.Replace(new([_brian, _john], [], [])).ShouldBeTrue();
        lineup.Players.Select(p => (p.PersonId, p.Sequence)).ShouldBe([(_brian.PersonId, 1), (_john.PersonId, 2)]);
        lineup.Staff.ShouldBeEmpty();
        lineup.Replace(new([_john, _brian], [], [])).ShouldBeTrue("the order is part of the selection");
        lineup.Replace(new([_john, _brian with { ShirtNumber = "9" }], [], [])).ShouldBeTrue();
    }

    [Fact]
    public void Nobody_plays_twice_and_a_player_may_be_staff()
    {
        var lineup = Lineup();
        Should.Throw<ArgumentException>(() => lineup.Replace(new([_john], [_john], [])));
        Should.Throw<ArgumentException>(() => lineup.Replace(new([], [], [_charles, _charles])));

        lineup.Replace(new([_john], [], [new(_john.PersonId, "HEAD_COACH"), new(_john.PersonId, "ANALYST")])).ShouldBeTrue();
    }

    [Fact]
    public void A_slot_has_no_lineup()
    {
        var slot = Contest.Generate(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_ASSOCIATION", Guid.CreateVersion7(), _planned);
        Should.Throw<ArgumentException>(() => ContestLineup.Create(slot.Participants[1]));
    }

    [Fact]
    public void A_submission_keeps_its_selection_and_each_move_is_recorded()
    {
        var lineup = Lineup();
        lineup.Replace(new([_john], [_brian], [_charles]));
        var added = Guid.CreateVersion7();

        lineup.Submit(Entries(john: added), requiresApproval: true, rulesVersion: 2, isShort: true, SystemActor.Instance, _now);
        (lineup.Status, lineup.Revision, lineup.RulesVersion, lineup.ShortConfirmed).ShouldBe((LineupStatus.Submitted, 1, 2, true));
        var first = lineup.Revisions.ShouldHaveSingleItem();
        (first.Revision, first.Kind, first.RulesVersion, first.ShortConfirmed, first.Reason).ShouldBe((1, LineupRevisionKind.Submit, 2, true, null));
        lineup.Players[0].RosterEntryId.ShouldBe(added, "taken off the roster and added again");
        var starter = JsonNode.Parse(first.CanonicalJson)!["starters"]![0]!;
        starter["rosterEntryId"]!.GetValue<Guid>().ShouldBe(added);
        starter["specialRoles"]!.AsArray().Select(r => r!.GetValue<string>()).ShouldBe(["CAPTAIN", "WICKET_KEEPER"]);

        lineup.Approve(Entries(), rulesVersion: 3, SystemActor.Instance, _now);
        (lineup.Status, lineup.Revision, lineup.RulesVersion, first.RulesVersion).ShouldBe((LineupStatus.Approved, 1, 3, 2));

        var kept = first.CanonicalJson;
        lineup.Return(" Wrong captain ", SystemActor.Instance, _now);
        (lineup.Status, lineup.ShortConfirmed, lineup.Players.Count).ShouldBe((LineupStatus.Draft, false, 2));
        lineup.Replace(new([_brian], [], []));
        lineup.Submit(Entries(), requiresApproval: false, rulesVersion: 3, isShort: false, SystemActor.Instance, _now);
        (lineup.Status, lineup.Revision).ShouldBe((LineupStatus.Approved, 2));
        first.CanonicalJson.ShouldBe(kept);
        var current = Guid.CreateVersion7();
        lineup.Lock(new Dictionary<Guid, Guid> { [_brian.PersonId] = current }, SystemActor.Instance, _now);
        lineup.Players.ShouldHaveSingleItem().RosterEntryId.ShouldBe(current, "taken off the roster and added again since the approval");
        (lineup.Status, lineup.Revision, lineup.Revisions.Count).ShouldBe((LineupStatus.Locked, 2, 2));
        Should.Throw<InvalidOperationException>(() => lineup.Lock(Entries(), SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => lineup.Return("Wrong captain", SystemActor.Instance, _now));

        lineup.StatusChanges.Select(c => (c.Revision, c.FromStatus, c.ToStatus, c.Reason)).ShouldBe(
        [
            (1, LineupStatus.Draft, LineupStatus.Submitted, null), (1, LineupStatus.Submitted, LineupStatus.Approved, null),
            (1, LineupStatus.Approved, LineupStatus.Draft, "Wrong captain"), (2, LineupStatus.Draft, LineupStatus.Approved, null),
            (2, LineupStatus.Approved, LineupStatus.Locked, null),
        ]);
    }

    [Fact]
    public void A_locked_player_without_an_entry_keeps_the_one_they_were_selected_with()
    {
        var lineup = Lineup();
        lineup.Replace(new([_john], [], []));
        lineup.Submit(Entries(), requiresApproval: false, rulesVersion: 1, isShort: true, SystemActor.Instance, _now);
        var selected = lineup.Players[0].RosterEntryId;

        lineup.Lock(new Dictionary<Guid, Guid>(), SystemActor.Instance, _now);

        (lineup.Status, lineup.Players[0].RosterEntryId).ShouldBe((LineupStatus.Locked, selected));
    }

    [Fact]
    public void Any_other_move_throws()
    {
        var draft = Lineup();
        draft.Replace(new([_john], [], []));
        Should.Throw<InvalidOperationException>(() => draft.Approve(Entries(), 1, SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => draft.Return("Wrong captain", SystemActor.Instance, _now));

        draft.Submit(Entries(), requiresApproval: false, rulesVersion: 1, isShort: false, SystemActor.Instance, _now);
        Should.Throw<InvalidOperationException>(() => draft.Submit(Entries(), true, 1, false, SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => draft.Approve(Entries(), 1, SystemActor.Instance, _now));
        Should.Throw<InvalidOperationException>(() => draft.Replace(new([_brian], [], [])));
        Should.Throw<ArgumentException>(() => draft.Return(" ", SystemActor.Instance, _now));
        draft.Revisions.Count.ShouldBe(1);
    }

    [Fact]
    public void A_late_change_is_the_next_revision_of_an_approved_lineup()
    {
        var lineup = Lineup();
        lineup.Replace(new([_john], [_brian], [_charles]));
        Should.Throw<InvalidOperationException>(() => Change(new([_brian], [], [])));
        lineup.Submit(Entries(), requiresApproval: false, rulesVersion: 1, isShort: false, SystemActor.Instance, _now);

        Change(new([_john], [_brian], [_charles])).ShouldBeFalse();
        lineup.Revision.ShouldBe(1);
        Should.Throw<ArgumentException>(() => Change(new([_brian], [], []), reason: " "));

        Change(new([_brian], [_john], [])).ShouldBeTrue();
        (lineup.Status, lineup.Revision, lineup.RulesVersion).ShouldBe((LineupStatus.Approved, 2, 2));
        var change = lineup.Revisions[1];
        (change.Kind, change.Reason, change.RulesVersion).ShouldBe((LineupRevisionKind.LateChange, "Hurt in the warm-up", 2));
        var bench = change.ToSelection().Bench.ShouldHaveSingleItem();
        (bench.PersonId, bench.RosterEntryId, bench.ShirtNumber, bench.Position).ShouldBe((_john.PersonId, _john.RosterEntryId, "1", "GK"));
        bench.SpecialRoles.ShouldBe(["CAPTAIN", "WICKET_KEEPER"]);
        lineup.Revisions[0].ToSelection().Staff.ShouldBe([_charles]);
        lineup.StatusChanges.Count.ShouldBe(1, "it stays approved");

        Change(new([_brian], [_john], []), isShort: true).ShouldBeTrue("the same players, now confirmed as short");
        (lineup.Revision, lineup.ShortConfirmed).ShouldBe((3, true));

        bool Change(LineupSelection selection, bool isShort = false, string reason = " Hurt in the warm-up ") =>
            lineup.ChangeLate(selection, 2, isShort, reason, SystemActor.Instance, _now);
    }

    private static Dictionary<Guid, Guid> Entries(Guid? john = null) =>
        new() { [_john.PersonId] = john ?? _john.RosterEntryId, [_brian.PersonId] = _brian.RosterEntryId };

    private static ContestLineup Lineup() => ContestLineup.Create(
        Contest.Generate(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_ASSOCIATION", Guid.CreateVersion7(), _planned).Participants[0]);
}
