using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// One run of <c>fixture.generate</c> that changed something (<c>operations.fixture_generation_runs</c>, append-only,
/// tenant-owned, S10 D5): the draw it read, the edition's rules version then, what it created and removed, and the
/// <see cref="FixturePlan"/>'s hash, so the same structure can be mapped again and compared.
/// </summary>
public sealed class FixtureGenerationRun : Entity, ITenantOwned
{
    public const int HashMaxLength = 71;

    public FixtureGenerationRun(
        Guid editionId,
        Guid drawId,
        string drawOutputHash,
        int rulesVersion,
        int contestsCreated,
        int draftsRemoved,
        string outputHash,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(drawOutputHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHash);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentOutOfRangeException.ThrowIfLessThan(rulesVersion, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(contestsCreated);
        ArgumentOutOfRangeException.ThrowIfNegative(draftsRemoved);
        if (editionId == Guid.Empty || drawId == Guid.Empty)
        {
            throw new ArgumentException("A generation run belongs to an edition and a draw.", nameof(editionId));
        }

        if (contestsCreated + draftsRemoved == 0)
        {
            throw new ArgumentException("A run that changes nothing isn't stored.", nameof(contestsCreated));
        }

        EditionId = editionId;
        DrawId = drawId;
        DrawOutputHash = drawOutputHash;
        RulesVersion = rulesVersion;
        ContestsCreated = contestsCreated;
        DraftsRemoved = draftsRemoved;
        OutputHash = outputHash;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private FixtureGenerationRun()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid EditionId { get; private set; }

    public Guid DrawId { get; private set; }

    /// <summary>The draw's own hash, as in <c>StageStructurePublished.V1</c>.</summary>
    public string DrawOutputHash { get; private set; } = string.Empty;

    public int RulesVersion { get; private set; }

    public int ContestsCreated { get; private set; }

    /// <summary>The drafts of an earlier draw deleted first, manual ones included.</summary>
    public int DraftsRemoved { get; private set; }

    public string OutputHash { get; private set; } = string.Empty;

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
