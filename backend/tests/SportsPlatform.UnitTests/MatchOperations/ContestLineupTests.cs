using SportsPlatform.Modules.MatchOperations.Domain;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>A lineup's draft (S11 D6): who has one, and that a save replaces the whole selection.</summary>
public sealed class ContestLineupTests
{
    private static readonly SelectedPlayer _john = new(Guid.CreateVersion7(), Guid.CreateVersion7(), "1", "GK", ["WICKET_KEEPER", "CAPTAIN"]);
    private static readonly SelectedPlayer _brian = new(Guid.CreateVersion7(), Guid.CreateVersion7(), null, null, []);
    private static readonly SelectedStaff _charles = new(Guid.CreateVersion7(), "HEAD_COACH");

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

    private static ContestLineup Lineup() => ContestLineup.Create(
        Contest.Generate(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_ASSOCIATION", Guid.CreateVersion7(), _planned).Participants[0]);
}
