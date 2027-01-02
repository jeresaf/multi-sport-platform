using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;

namespace SportsPlatform.Modules.MatchOperations.Domain;

/// <summary>
/// One change of a published contest's status (<c>operations.contest_status_changes</c>, append-only, tenant-owned, S10
/// D14). Its reason is kept permanently: never personal data.
/// </summary>
public sealed class ContestStatusChange : Entity, ITenantOwned
{
    private ContestStatusChange()
    {
    }

    internal ContestStatusChange(
        Guid contestId, ContestStatus from, ContestStatus to, string? reason, string? publicNote, ICurrentActor actor, DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        ContestId = contestId;
        FromStatus = from;
        ToStatus = to;
        Reason = reason;
        PublicNote = publicNote;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid ContestId { get; private set; }

    public ContestStatus FromStatus { get; private set; }

    public ContestStatus ToStatus { get; private set; }

    /// <summary>For the organisation only; null for a start, a resume and an end, which need none (S11 D13).</summary>
    public string? Reason { get; private set; }

    /// <summary>What fans may read of it.</summary>
    public string? PublicNote { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
