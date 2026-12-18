using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Editions;

/// <summary>
/// One row of an edition's status history (<c>competition.edition_status_changes</c>, append-only, tenant-owned, S09
/// D1, D4). <see cref="FromStatus"/> is null only on the row written when the edition is created. The reason is free
/// text kept permanently: never personal data.
/// </summary>
public sealed class EditionStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of an edition's history; the edition writes one with every status change.</summary>
    public EditionStatusChange(
        Guid editionId,
        EditionStatus? fromStatus,
        EditionStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (editionId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to an edition.", nameof(editionId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        EditionId = editionId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private EditionStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid EditionId { get; private set; }

    public EditionStatus? FromStatus { get; private set; }

    public EditionStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
