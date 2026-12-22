using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;

namespace SportsPlatform.Modules.Competitions.Domain.Draws;

/// <summary>
/// A stage of a draw's structure (<c>competition.stages</c>, append-only, tenant-owned, S09 D13), with its rounds in
/// playing order: written once with its draw, never changed.
/// </summary>
public sealed class Stage : Entity, ITenantOwned
{
    private readonly List<Round> _rounds = [];

    private Stage()
    {
    }

    internal Stage(Guid drawId, int position, GeneratedStage generated)
        : base(NewId())
    {
        DrawId = drawId;
        Position = position;
        Code = generated.Code;
        Type = generated.Type;
        _rounds.AddRange(generated.Rounds.Select(round => new Round(Id, round)));
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid DrawId { get; private set; }

    /// <summary>The stage's place in the format, from 1.</summary>
    public int Position { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public StageType Type { get; private set; }

    public IReadOnlyList<Round> Rounds => _rounds;
}

/// <summary>
/// A round of a stage (<c>competition.rounds</c>, append-only): its number in playing order, its code
/// (<c>ROUND_3</c>, <c>SEMI_FINALS</c>), a knockout round's bracket places left, and its pairings.
/// </summary>
public sealed class Round : Entity, ITenantOwned
{
    private readonly List<Pairing> _pairings = [];

    private Round()
    {
    }

    internal Round(Guid stageId, GeneratedRound generated)
        : base(NewId())
    {
        StageId = stageId;
        Number = generated.Number;
        Code = generated.Code;
        BracketPlaces = generated.BracketPlaces;
        for (var i = 0; i < generated.Pairings.Count; i++)
        {
            _pairings.Add(new Pairing(Id, i + 1, generated.Pairings[i]));
        }
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid StageId { get; private set; }

    public int Number { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public int? BracketPlaces { get; private set; }

    public IReadOnlyList<Pairing> Pairings => _pairings;
}

/// <summary>
/// A pairing of a round (<c>competition.pairings</c>, append-only), coded <c>&lt;round code&gt;_&lt;n&gt;</c>. Each side
/// is an entrant (its registration), the winner or loser of an earlier pairing (that pairing's code) or a bye; a bye
/// pairing makes no contest.
/// </summary>
public sealed class Pairing : Entity, ITenantOwned
{
    private Pairing()
    {
    }

    internal Pairing(Guid roundId, int number, GeneratedPairing generated)
        : base(NewId())
    {
        RoundId = roundId;
        Number = number;
        Code = generated.Code;
        (HomeKind, HomeRegistrationId, HomeReference) = SideOf(generated.Home);
        (AwayKind, AwayRegistrationId, AwayReference) = SideOf(generated.Away);
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid RoundId { get; private set; }

    /// <summary>The pairing's place in its round, from 1.</summary>
    public int Number { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public PairingSideKind HomeKind { get; private set; }

    /// <summary>The home entrant's registration when <see cref="HomeKind"/> is an entrant.</summary>
    public Guid? HomeRegistrationId { get; private set; }

    /// <summary>The earlier pairing's code when <see cref="HomeKind"/> is a winner or loser of one.</summary>
    public string? HomeReference { get; private set; }

    public PairingSideKind AwayKind { get; private set; }

    public Guid? AwayRegistrationId { get; private set; }

    public string? AwayReference { get; private set; }

    public bool IsBye => HomeKind == PairingSideKind.Bye || AwayKind == PairingSideKind.Bye;

    private static (PairingSideKind Kind, Guid? RegistrationId, string? Reference) SideOf(PairingSide side) => side.Kind switch
    {
        PairingSideKind.Entrant => (side.Kind, Guid.Parse(side.Reference!), null),
        PairingSideKind.WinnerOf or PairingSideKind.LoserOf => (side.Kind, null, side.Reference),
        _ => (side.Kind, null, null),
    };
}
