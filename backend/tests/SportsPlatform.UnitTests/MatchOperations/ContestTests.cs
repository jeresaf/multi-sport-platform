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

    private static Contest Add(PlannedContest planned) =>
        Contest.AddByHand(Guid.CreateVersion7(), Guid.CreateVersion7(), "FOOTBALL_11", Guid.CreateVersion7(), planned);

    private static PlannedContest Planned(Guid? pairing, PlannedSide home, PlannedSide away) =>
        new(Guid.CreateVersion7(), 1, "MAIN", Guid.CreateVersion7(), 1, "ROUND_1", pairing, pairing is null ? null : "ROUND_1_1", 4, home, away);
}
