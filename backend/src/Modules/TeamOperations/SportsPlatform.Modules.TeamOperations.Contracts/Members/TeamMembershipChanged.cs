using SportsPlatform.BuildingBlocks.Messaging;

namespace SportsPlatform.Modules.TeamOperations.Contracts.Members;

/// <summary>
/// A player membership or a staff assignment was created (current or past), corrected, suspended, reinstated, ended or
/// voided (S08 D16). One event per change, in the transaction of the change; a move publishes two (the old membership
/// <see cref="MembershipChange.Ended"/>, the new one <see cref="MembershipChange.Created"/>). IDs and codes only
/// (ADR-0015): no names, no reasons, no notes. <c>Variant</c> is the team's sport variant code; the dates are days in the
/// tenant's calendar, <c>EndDate</c> the last day as a member (null while open). Each event carries the membership's
/// whole state after the change. Events of one membership arrive in order; events of different memberships may not, so
/// a move's <c>CREATED</c> can arrive before its <c>ENDED</c>: consumers must not rely on order across memberships
/// (review #154 R6).
/// </summary>
public static class TeamMembershipChanged
{
    public sealed record V1(
        Guid TenantId,
        Guid MembershipId,
        MembershipKind Kind,
        Guid TeamId,
        Guid PersonId,
        string Variant,
        MembershipStatus Status,
        DateOnly StartDate,
        DateOnly? EndDate,
        MembershipChange Change) : IIntegrationEvent;
}
