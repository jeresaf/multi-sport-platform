using System.Text.Json.Nodes;
using SportsPlatform.Modules.Competitions.Contracts.Stages;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Hashing;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>A contest to create: where it stands in the structure, the pairing it plays (none for an extra contest, D7) and its sides.</summary>
public sealed record PlannedContest(
    Guid StageId,
    int StagePosition,
    string StageCode,
    Guid RoundId,
    int RoundNumber,
    string RoundCode,
    Guid? PairingId,
    string? PairingCode,
    int Sequence,
    PlannedSide Home,
    PlannedSide Away);

/// <summary>A side: an entrant's registration and team, or the code of the pairing whose winner or loser takes it.</summary>
public sealed record PlannedSide(ParticipantKind Kind, Guid? RegistrationId, Guid? TeamId, string? SourcePairingCode);

/// <summary>
/// The contests a published structure gives (S10 D4–D6): one for each pairing that isn't a bye, in the structure's order. A
/// pure function, so one structure always gives the same <see cref="OutputHash"/>.
/// </summary>
public sealed class FixturePlan
{
    private FixturePlan(IReadOnlyList<PlannedContest> contests)
    {
        Contests = contests;
        OutputHash = HashOf(contests);
    }

    public IReadOnlyList<PlannedContest> Contests { get; }

    /// <summary>
    /// <c>sha256:</c> over the canonical JSON of the contests in order: stage, round, pairing code and sides. Row IDs are left
    /// out; the entrants are their registrations.
    /// </summary>
    public string OutputHash { get; }

    public static FixturePlan Of(PublishedStructureView structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        return new FixturePlan(
        [
            .. from stage in structure.Stages.Select((view, index) => (View: view, Position: index + 1))
               from round in stage.View.Rounds
               from pairing in round.Pairings.Select((view, index) => (View: view, Sequence: index + 1))
               where !pairing.View.IsBye
               select new PlannedContest(
                   stage.View.StageId,
                   stage.Position,
                   stage.View.Code,
                   round.RoundId,
                   round.Number,
                   round.Code,
                   pairing.View.PairingId,
                   pairing.View.Code,
                   pairing.Sequence,
                   SideOf(pairing.View.Home),
                   SideOf(pairing.View.Away)),
        ]);
    }

    private static PlannedSide SideOf(PairingSideView side) => side.Kind switch
    {
        PairingSideKind.Entrant => new(ParticipantKind.Entrant, side.RegistrationId, side.TeamId, null),
        PairingSideKind.WinnerOf => new(ParticipantKind.WinnerOf, null, null, side.PairingCode),
        PairingSideKind.LoserOf => new(ParticipantKind.LoserOf, null, null, side.PairingCode),
        _ => throw new ArgumentOutOfRangeException(nameof(side), side.Kind, "A bye makes no contest."),
    };

    private static string HashOf(IEnumerable<PlannedContest> contests) =>
        CanonicalJson.Hash(new JsonArray([.. contests.Select(contest => new JsonObject
        {
            ["stage"] = contest.StageCode,
            ["round"] = contest.RoundCode,
            ["pairing"] = contest.PairingCode,
            ["home"] = JsonOf(contest.Home),
            ["away"] = JsonOf(contest.Away),
        })]));

    private static JsonObject JsonOf(PlannedSide side) => new()
    {
        ["kind"] = side.Kind switch
        {
            ParticipantKind.Entrant => "ENTRANT",
            ParticipantKind.WinnerOf => "WINNER_OF",
            ParticipantKind.LoserOf => "LOSER_OF",
            _ => throw new ArgumentOutOfRangeException(nameof(side), side.Kind, null),
        },
        ["reference"] = side.RegistrationId?.ToString() ?? side.SourcePairingCode,
    };
}
