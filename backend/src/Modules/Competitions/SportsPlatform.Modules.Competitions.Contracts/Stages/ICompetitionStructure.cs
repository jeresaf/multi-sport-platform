using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Formats.Generation;
using SportsPlatform.Modules.SportsConfiguration.Contracts.Rulesets;

namespace SportsPlatform.Modules.Competitions.Contracts.Stages;

/// <summary>
/// An edition as other modules read it (S09 D17, T5b2), for S10's fixtures: its dates and status, its frozen rules
/// versions with their snapshots, its approved entrants and its published structure. Under the scope's tenant; checks no
/// action (the caller checks its own) and takes no lock.
/// </summary>
public interface ICompetitionStructure
{
    /// <summary>The edition, or null when the tenant has no edition <paramref name="editionId"/>.</summary>
    Task<EditionStructureView?> GetAsync(Guid editionId, CancellationToken cancellationToken);

    /// <summary>
    /// The editions among <paramref name="editionIds"/> that exist in the scope's tenant, in no particular order, without their
    /// structures (S11 D10): what S11's match board needs of many at once. The number of queries doesn't grow with them.
    /// </summary>
    Task<IReadOnlyList<EditionOutlineView>> GetOutlinesAsync(IReadOnlyCollection<Guid> editionIds, CancellationToken cancellationToken);
}

/// <summary>An edition's status, frozen rules versions and approved entrants, as <see cref="EditionStructureView"/> gives them.</summary>
public sealed record EditionOutlineView(
    Guid EditionId, EditionState Status, IReadOnlyList<EditionRulesView> RulesVersions, IReadOnlyList<EntrantView> Entrants);

/// <summary>
/// An edition. <see cref="CurrentRules"/> is null while its rules are a draft (not frozen: no version yet);
/// <see cref="RulesVersions"/> lists every frozen version, oldest first, the current one last. <see cref="Entrants"/> are
/// the approved registrations in registration order. <see cref="Structure"/> is null unless the structure is published:
/// a draft or reopened structure isn't one fixtures may come from. A published pairing can name a registration that is no
/// longer in <see cref="Entrants"/> (withdrawn or disqualified after publishing, S09 D8); its side still gives the team.
/// </summary>
public sealed record EditionStructureView(
    Guid EditionId,
    Guid CompetitionId,
    string Variant,
    DateOnly StartDate,
    DateOnly EndDate,
    EditionState Status,
    EditionRulesView? CurrentRules,
    IReadOnlyList<EditionRulesView> RulesVersions,
    IReadOnlyList<EntrantView> Entrants,
    PublishedStructureView? Structure);

/// <summary>A frozen rules version: its number, its snapshot and the instant it took effect (a contest starting at or after it plays under it).</summary>
public sealed record EditionRulesView(int Version, RulesSnapshot Snapshot, DateTimeOffset EffectiveFrom);

/// <summary>An entrant: its approved registration and the team entered.</summary>
public sealed record EntrantView(Guid RegistrationId, Guid TeamId);

/// <summary>
/// The published structure: the draw it came from (<see cref="DrawId"/> and <see cref="OutputHash"/> as in
/// <c>StageStructurePublished.V1</c>) and its stages in the format's order. Stage, round and pairing IDs belong to that
/// draw and never change; a new draw has new ones.
/// </summary>
public sealed record PublishedStructureView(Guid DrawId, string OutputHash, IReadOnlyList<StageView> Stages);

/// <summary>A stage, with its rounds in playing order.</summary>
public sealed record StageView(Guid StageId, string Code, StageType Type, IReadOnlyList<RoundView> Rounds);

/// <summary>A round: its number in playing order, its code (<c>ROUND_3</c>, <c>SEMI_FINALS</c>), a knockout round's bracket places left, and its pairings.</summary>
public sealed record RoundView(Guid RoundId, int Number, string Code, int? BracketPlaces, IReadOnlyList<PairingView> Pairings);

/// <summary>A pairing, coded <c>&lt;round code&gt;_&lt;n&gt;</c>, in its round's order. A bye makes no contest.</summary>
public sealed record PairingView(Guid PairingId, string Code, PairingSideView Home, PairingSideView Away, bool IsBye);

/// <summary>
/// A pairing's side: an entrant (<see cref="RegistrationId"/> and its <see cref="TeamId"/>, whatever the registration's
/// status now), the winner or loser of an earlier pairing
/// (<see cref="PairingCode"/>), or a bye (neither).
/// </summary>
public sealed record PairingSideView(PairingSideKind Kind, Guid? RegistrationId, string? PairingCode, Guid? TeamId);

/// <summary>
/// An edition's status (docs/domain/state-machines.md, Edition) as S09 builds it. S13 adds <c>COMPLETED</c>,
/// <c>CLOSED</c> and <c>ARCHIVED</c>: don't treat this list as complete.
/// </summary>
public enum EditionState
{
    Draft,
    RegistrationOpen,
    RegistrationClosed,
    InProgress,
    Cancelled,
}
