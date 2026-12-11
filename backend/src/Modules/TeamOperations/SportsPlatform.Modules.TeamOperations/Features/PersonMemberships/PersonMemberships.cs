using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.PersonMemberships;

/// <summary>
/// <c>/api/admin/v1/people/{personId}/player-memberships</c> and <c>…/staff-assignments</c> (S08 D17): a person's
/// memberships across the tenant's teams. Tenant-wide reads only: a person spans teams, so no team scope applies (a team
/// manager is refused).
/// </summary>
internal static class PersonMembershipsEndpoints
{
    public const string Tag = "Person memberships";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/people/{personId:guid}").WithTags(Tag);
}

/// <summary>
/// A person's player membership (S08 D17, D18): the team named as it was on the membership's start date, the dates,
/// status, position, shirt number and loan flag (<c>PUBLIC</c>); the end reason and the version (<c>INTERNAL</c>).
/// </summary>
public sealed record PersonPlayerMembershipResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] PlayerMembershipStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Public)] string? Position,
    [property: PersonalData(PersonalDataClass.Public)] string? ShirtNumber,
    [property: PersonalData(PersonalDataClass.Public)] bool IsLoan,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record PersonPlayerMembershipsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PersonPlayerMembershipResponse> Items);

/// <summary>A person's staff assignment (S08 D17, D18), as <see cref="PersonPlayerMembershipResponse"/> with the role.</summary>
public sealed record PersonStaffAssignmentResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MembershipTeamResponse Team,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Role,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] StaffAssignmentStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record PersonStaffAssignmentsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<PersonStaffAssignmentResponse> Items);
