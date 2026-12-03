using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Privacy;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments;

/// <summary>
/// An assignment in a team's list (S08 D17, D18): who, which role, from and to when and status are <c>PUBLIC</c>; the end
/// reason and the version are <c>INTERNAL</c>.
/// </summary>
public sealed record StaffAssignmentSummaryResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] MemberPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Public)] string Role,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] StaffAssignmentStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version);

public sealed record ListStaffAssignmentsResponse(
    [property: PersonalData(PersonalDataClass.Public)] IReadOnlyList<StaffAssignmentSummaryResponse> Items);

/// <summary>One row of an assignment's status history (S08 D10, D18: internal).</summary>
public sealed record StaffAssignmentStatusChangeResponse(
    [property: PersonalData(PersonalDataClass.Internal)] Guid Id,
    [property: PersonalData(PersonalDataClass.Internal)] StaffAssignmentStatus? FromStatus,
    [property: PersonalData(PersonalDataClass.Internal)] StaffAssignmentStatus ToStatus,
    [property: PersonalData(PersonalDataClass.Internal)] string? Reason,
    [property: PersonalData(PersonalDataClass.Internal)] ActorKind ActorKind,
    [property: PersonalData(PersonalDataClass.Internal)] Guid ActorId,
    [property: PersonalData(PersonalDataClass.Internal)] DateTimeOffset OccurredAt);

/// <summary>
/// An assignment as the admin reads it (S08 D17): the list's fields, the team and variant, the end note and source
/// (<c>INTERNAL</c>), and the status history, newest first. <c>version</c> is also the <c>ETag</c>.
/// </summary>
public sealed record StaffAssignmentResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] Guid TeamId,
    [property: PersonalData(PersonalDataClass.Public)] MemberPersonResponse Person,
    [property: PersonalData(PersonalDataClass.Public)] string Variant,
    [property: PersonalData(PersonalDataClass.Public)] string Role,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate,
    [property: PersonalData(PersonalDataClass.Public)] StaffAssignmentStatus Status,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipEndReason? EndReason,
    [property: PersonalData(PersonalDataClass.Internal)] string? EndNote,
    [property: PersonalData(PersonalDataClass.Internal)] MembershipSource Source,
    [property: PersonalData(PersonalDataClass.Internal)] IReadOnlyList<StaffAssignmentStatusChangeResponse> StatusHistory,
    [property: PersonalData(PersonalDataClass.Internal)] uint Version)
{
    public void SetETag(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.ETag = RowVersion.EntityTag(Version).ToString();
    }
}

/// <summary>
/// The assignment in the way of a create (S08 D10; owner, S08-T2 plan): the person's assignment to the same role in the
/// same team whose dates overlap, open (<c>endDate</c> null) or ended. An open one is ended first, an ended one recorded
/// by mistake voided (<c>POST …/end</c> with <c>ADDED_IN_ERROR</c>).
/// </summary>
public sealed record CurrentStaffAssignmentResponse(
    [property: PersonalData(PersonalDataClass.Public)] Guid Id,
    [property: PersonalData(PersonalDataClass.Public)] string Role,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly StartDate,
    [property: PersonalData(PersonalDataClass.Public)] DateOnly? EndDate)
{
    public static CurrentStaffAssignmentResponse From(StaffAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        return new(assignment.Id, assignment.Role, assignment.StartDate, assignment.EndDate);
    }
}

/// <summary>
/// The Problem Details of a create refused with <c>409</c>, for the OpenAPI document and the generated client:
/// <c>current</c> is present only with <c>STAFF_ASSIGNMENT_EXISTS</c>.
/// </summary>
public sealed class StaffAssignmentConflictProblem : ProblemDetails
{
    [PersonalData(PersonalDataClass.Public)]
    public CurrentStaffAssignmentResponse? Current { get; init; }
}
