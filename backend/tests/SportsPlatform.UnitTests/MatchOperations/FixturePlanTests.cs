using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;

namespace SportsPlatform.UnitTests.MatchOperations;

/// <summary>What a published structure's pairings become (S10 D4–D6): the order, the sides, the byes and the hash.</summary>
public sealed class FixturePlanTests
{
    private static readonly Guid _swifts = Guid.CreateVersion7();
    private static readonly Guid _kestrels = Guid.CreateVersion7();
    private static readonly Guid _comets = Guid.CreateVersion7();

    [Fact]
    public void Each_pairing_that_isn_t_a_bye_gives_a_contest_in_the_structure_s_order()
    {
        var structure = Knockout(_swifts, _kestrels, _comets);

        var contests = FixturePlan.Of(structure).Contests;

        contests.Select(c => (c.StagePosition, c.StageCode, c.RoundNumber, c.RoundCode, c.PairingCode, c.Sequence)).ShouldBe(
        [
            (1, "MAIN", 1, "SEMI_FINALS", "SEMI_FINALS_2", 2),
            (1, "MAIN", 2, "THIRD_PLACE", "THIRD_PLACE_1", 1),
            (1, "MAIN", 3, "FINAL", "FINAL_1", 1),
            (2, "PLAY_OFF", 1, "ROUND_1", "ROUND_1_1", 1),
        ]);
        var semiFinal = structure.Stages[0].Rounds[0].Pairings[1];
        contests[0].PairingId.ShouldBe(semiFinal.PairingId);
        (contests[0].StageId, contests[0].RoundId).ShouldBe((structure.Stages[0].StageId, structure.Stages[0].Rounds[0].RoundId));
        contests[0].Home.ShouldBe(new PlannedSide(ParticipantKind.Entrant, _kestrels, semiFinal.Home.TeamId, null));
        contests[1].Home.ShouldBe(new PlannedSide(ParticipantKind.LoserOf, null, null, "SEMI_FINALS_2"));
        contests[2].Away.ShouldBe(new PlannedSide(ParticipantKind.WinnerOf, null, null, "SEMI_FINALS_2"));
    }

    // D5: the row IDs differ in every draw, so the hash leaves them out.
    [Fact]
    public void The_hash_follows_the_codes_and_the_entrants_not_the_rows()
    {
        var hash = FixturePlan.Of(Knockout(_swifts, _kestrels, _comets)).OutputHash;

        hash.ShouldMatch("^sha256:[0-9a-f]{64}$");
        FixturePlan.Of(Knockout(_swifts, _kestrels, _comets)).OutputHash.ShouldBe(hash);
        FixturePlan.Of(Knockout(_swifts, _comets, _kestrels)).OutputHash.ShouldNotBe(hash, "home and away swapped");
    }

    /// <summary>Three entrants (a bye, a semi-final, third place and the final) and a second stage of one pairing.</summary>
    private static PublishedStructureView Knockout(Guid first, Guid second, Guid third)
    {
        PairingSideView bye = new(PairingSideKind.Bye, null, null, null);
        return new PublishedStructureView(
            Guid.CreateVersion7(),
            "sha256:" + new string('a', 64),
            [
                Stage("MAIN", StageType.Knockout,
                    Round(1, "SEMI_FINALS", Pairing("SEMI_FINALS_1", Entrant(first), bye), Pairing("SEMI_FINALS_2", Entrant(second), Entrant(third))),
                    Round(2, "THIRD_PLACE", Pairing("THIRD_PLACE_1", Slot(PairingSideKind.LoserOf), Slot(PairingSideKind.LoserOf))),
                    Round(3, "FINAL", Pairing("FINAL_1", Entrant(first), Slot(PairingSideKind.WinnerOf)))),
                Stage("PLAY_OFF", StageType.Single, Round(1, "ROUND_1", Pairing("ROUND_1_1", Entrant(second), Entrant(third)))),
            ]);

        static StageView Stage(string code, StageType type, params RoundView[] rounds) => new(Guid.CreateVersion7(), code, type, rounds);
        static RoundView Round(int number, string code, params PairingView[] pairings) => new(Guid.CreateVersion7(), number, code, null, pairings);
        static PairingView Pairing(string code, PairingSideView home, PairingSideView away) =>
            new(Guid.CreateVersion7(), code, home, away, away.Kind == PairingSideKind.Bye);
        static PairingSideView Entrant(Guid registration) => new(PairingSideKind.Entrant, registration, null, Guid.CreateVersion7());
        static PairingSideView Slot(PairingSideKind kind) => new(kind, null, "SEMI_FINALS_2", null);
    }
}
