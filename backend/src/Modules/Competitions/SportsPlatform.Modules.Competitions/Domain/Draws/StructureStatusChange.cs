using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.Competitions.Domain.Draws;

/// <summary>
/// One row of an edition's structure history (<c>competition.structure_status_changes</c>, append-only, tenant-owned, S09
/// D13; owner, S09-T5b plan): a draw (<c>NONE | DRAFT → DRAFT</c>), a publish (<c>DRAFT → PUBLISHED</c>) or a reopen
/// (<c>PUBLISHED → DRAFT</c>, with its reason), each naming the draw it concerns. <see cref="Sequence"/> orders an
/// edition's rows: a draw and a publish can share an instant, and version 7 IDs made in one millisecond aren't ordered.
/// The reason is free text kept permanently: never personal data.
/// </summary>
public sealed class StructureStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of an edition's structure history; the edition writes one with every structure move.</summary>
    public StructureStatusChange(
        Guid editionId,
        Guid drawId,
        StructureStatus fromStatus,
        StructureStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (editionId == Guid.Empty || drawId == Guid.Empty)
        {
            throw new ArgumentException("A structure move belongs to an edition and a draw.", nameof(editionId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        EditionId = editionId;
        DrawId = drawId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private StructureStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    /// <summary>Set by the database (an identity column): the order the moves were made in.</summary>
    public long Sequence { get; private set; }

    public Guid EditionId { get; private set; }

    /// <summary>The draw drawn, published or reopened.</summary>
    public Guid DrawId { get; private set; }

    public StructureStatus FromStatus { get; private set; }

    public StructureStatus ToStatus { get; private set; }

    /// <summary>A reopen's reason; null for a draw or a publish.</summary>
    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
