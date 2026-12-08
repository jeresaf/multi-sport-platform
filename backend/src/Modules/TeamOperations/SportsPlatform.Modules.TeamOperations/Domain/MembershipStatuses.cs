using SportsPlatform.Modules.TeamOperations.Contracts.Members;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;

namespace SportsPlatform.Modules.TeamOperations.Domain;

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
