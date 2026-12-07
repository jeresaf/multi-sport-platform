using SportsPlatform.BuildingBlocks.Domain;
using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.Modules.TeamOperations.Domain;

/// <summary>
/// A player membership or staff assignment changed (S08 D16), with its state after the change: raised by the aggregate,
/// published as <c>TeamMembershipChanged.V1</c> in the same transaction.
/// </summary>
public sealed record MembershipChangedDomainEvent(
    Guid MembershipId,
    MembershipKind Kind,
    Guid TeamId,
    Guid PersonId,
    string Variant,
    MembershipStatus Status,
    DateOnly StartDate,
    DateOnly? EndDate,
    MembershipChange Change) : IDomainEvent;

/// <summary>The stored states of memberships and assignments as Contracts name them.</summary>
public static class MembershipStatuses
{
    public static MembershipStatus From(PlayerMembershipStatus status) => status switch
    {
        PlayerMembershipStatus.Active => MembershipStatus.Active,
        PlayerMembershipStatus.Suspended => MembershipStatus.Suspended,
        PlayerMembershipStatus.Ended => MembershipStatus.Ended,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static MembershipStatus From(StaffAssignmentStatus status) => status switch
    {
        StaffAssignmentStatus.Active => MembershipStatus.Active,
        StaffAssignmentStatus.Suspended => MembershipStatus.Suspended,
        StaffAssignmentStatus.Ended => MembershipStatus.Ended,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}
