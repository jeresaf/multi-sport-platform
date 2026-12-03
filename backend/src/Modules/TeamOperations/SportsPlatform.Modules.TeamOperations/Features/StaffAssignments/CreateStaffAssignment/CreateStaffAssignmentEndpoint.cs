using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.GetStaffAssignment;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.CreateStaffAssignment;

internal static class CreateStaffAssignmentEndpoint
{
    public static void Map(IEndpointRouteBuilder assignments) => assignments
        .MapPost("", HandleAsync)
        .WithName("CreateStaffAssignment")
        .WithSummary("Add a person to a team's staff")
        .WithDescription(
            "Assigns the person to the team in `role`, a staff role code of the team's variant (else " +
            "STAFF_ASSIGNMENT_ROLE_UNKNOWN), from `startDate` (the tenant's today when left out; a later day is " +
            "STAFF_ASSIGNMENT_START_IN_FUTURE). The team must be the tenant's (else STAFF_ASSIGNMENT_TEAM_NOT_FOUND) and, for " +
            "a current assignment, not disbanded or archived (STAFF_ASSIGNMENT_TEAM_UNAVAILABLE); the person ACTIVE " +
            "(STAFF_ASSIGNMENT_PERSON_UNAVAILABLE) with an ACTIVE staff profile holding a capability for the variant and " +
            "role (STAFF_ASSIGNMENT_CAPABILITY_REQUIRED). One person may hold several roles in a team and work for several " +
            "teams; an assignment of the person to the same role in this team whose dates overlap these, open or ended, is " +
            "STAFF_ASSIGNMENT_EXISTS with `current` (one ended as ADDED_IN_ERROR counts in no rule). A past assignment also " +
            "sends `endDate` (on or after `startDate`, not after today, else STAFF_ASSIGNMENT_DATES_INVALID) and " +
            "`endReason` (not ADDED_IN_ERROR or LOAN_RETURNED): it is stored ENDED and needs only that the team and the " +
            "person exist, whatever their status. `endNote` is needed with OTHER and kept permanently: don't include " +
            "personal data. A staff role grants no access to the platform. Answers the assignment as " +
            "GET …/{assignmentId} does.")
        .RequireAction(TeamOperationsActions.StaffAssignmentCreate)
        .ValidateRequest<CreateStaffAssignmentRequest>(CommonErrors.InvalidRequest)
        .ReturnsETag()
        .ProducesErrors(
            TeamOperationsErrors.StaffAssignmentStartInFuture, TeamOperationsErrors.StaffAssignmentDatesInvalid,
            TeamOperationsErrors.StaffAssignmentTeamNotFound, TeamOperationsErrors.StaffAssignmentTeamUnavailable,
            TeamOperationsErrors.StaffAssignmentRoleUnknown, TeamOperationsErrors.StaffAssignmentPersonUnavailable,
            TeamOperationsErrors.StaffAssignmentCapabilityRequired, TeamOperationsErrors.StaffAssignmentExists)
        .ProducesProblem<StaffAssignmentConflictProblem>(StatusCodes.Status409Conflict);

    private static async Task<Results<Created<StaffAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        CreateStaffAssignmentRequest request,
        CreateStaffAssignmentHandler handler,
        GetStaffAssignmentHandler read,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var (assignmentId, refusal) = await handler.HandleAsync(teamId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        // Saved and committed: the read is not cancelled with the request.
        var assignment = await read.HandleAsync(teamId, assignmentId!.Value, CancellationToken.None);
        assignment.Value.SetETag(response);
        return TypedResults.Created(StaffAssignmentsEndpoints.PathOf(teamId, assignmentId.Value), assignment.Value);
    }
}
