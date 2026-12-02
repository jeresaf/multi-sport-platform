using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;

/// <summary>
/// One row of a membership's status history (<c>teamops.player_membership_status_changes</c>, append-only,
/// tenant-owned, S08 D2). <see cref="FromStatus"/> is null only on the row written when the membership is created. The
/// reason is free text kept permanently: never personal data.
/// </summary>
public sealed class PlayerMembershipStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of a membership's history; the membership writes one with every status change.</summary>
    public PlayerMembershipStatusChange(
        Guid membershipId,
        PlayerMembershipStatus? fromStatus,
        PlayerMembershipStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (membershipId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to a membership.", nameof(membershipId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        MembershipId = membershipId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private PlayerMembershipStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid MembershipId { get; private set; }

    public PlayerMembershipStatus? FromStatus { get; private set; }

    public PlayerMembershipStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
