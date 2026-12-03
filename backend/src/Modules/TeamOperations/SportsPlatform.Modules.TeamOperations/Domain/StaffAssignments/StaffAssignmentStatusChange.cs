using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Domain;

namespace SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

/// <summary>
/// One row of an assignment's status history (<c>teamops.staff_assignment_status_changes</c>, append-only,
/// tenant-owned, S08 D10). <see cref="FromStatus"/> is null only on the row written when the assignment is created. The
/// reason is free text kept permanently: never personal data.
/// </summary>
public sealed class StaffAssignmentStatusChange : Entity, ITenantOwned
{
    public const int ReasonMaxLength = 500;

    /// <summary>A row of an assignment's history; the assignment writes one with every status change.</summary>
    public StaffAssignmentStatusChange(
        Guid assignmentId,
        StaffAssignmentStatus? fromStatus,
        StaffAssignmentStatus toStatus,
        string? reason,
        ICurrentActor actor,
        DateTimeOffset occurredAt)
        : base(NewId())
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (assignmentId == Guid.Empty)
        {
            throw new ArgumentException("A status change belongs to an assignment.", nameof(assignmentId));
        }

        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, ReasonMaxLength, nameof(reason));
        }

        AssignmentId = assignmentId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Reason = reason;
        ActorKind = actor.Kind;
        ActorId = actor.ActorId;
        OccurredAt = occurredAt;
    }

    private StaffAssignmentStatusChange()
    {
    }

    /// <summary>Stamped from the tenant context when saved.</summary>
    public Guid TenantId { get; private set; }

    public Guid AssignmentId { get; private set; }

    public StaffAssignmentStatus? FromStatus { get; private set; }

    public StaffAssignmentStatus ToStatus { get; private set; }

    public string? Reason { get; private set; }

    public ActorKind ActorKind { get; private set; }

    public Guid ActorId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }
}
