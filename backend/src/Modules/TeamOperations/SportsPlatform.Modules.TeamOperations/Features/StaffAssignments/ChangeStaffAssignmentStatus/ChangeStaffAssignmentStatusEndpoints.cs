using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.GetStaffAssignment;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ChangeStaffAssignmentStatus;

/// <summary><c>POST …/staff-assignments/{assignmentId}/{suspend|reinstate|end}</c> (S08 D10): one action each.</summary>
internal static class ChangeStaffAssignmentStatusEndpoints
{
    private const string _common =
        "An assignment of another team is STAFF_ASSIGNMENT_NOT_FOUND here; any other move is STAFF_ASSIGNMENT_STATUS_INVALID. " +
        "Send `version` or `If-Match` from the last read to get 409 STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT if the " +
        "assignment changed since. Answers the assignment as GET …/{assignmentId} does.";

    private const string _keptNote = "is kept permanently in the history and the audit trail: don't include personal data.";

    private static readonly Error[] _errors =
    [
        TeamOperationsErrors.StaffAssignmentNotFound, TeamOperationsErrors.StaffAssignmentStatusInvalid,
        TeamOperationsErrors.StaffAssignmentConcurrencyConflict,
    ];

    public static void Map(IEndpointRouteBuilder assignments)
    {
        assignments
            .MapPost("/{assignmentId:guid}/suspend", (
                    Guid teamId, Guid assignmentId, SuspendStaffAssignmentRequest request, ChangeStaffAssignmentStatusHandler handler,
                    GetStaffAssignmentHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, assignmentId, read, httpContext,
                    ifMatch => handler.SuspendAsync(teamId, assignmentId, request, ifMatch, cancellationToken)))
            .WithName("SuspendStaffAssignment")
            .WithSummary("Suspend a staff assignment")
            .WithDescription(
                "ACTIVE → SUSPENDED, with a reason (body `{ \"reason\": … }`, required). The assignment keeps its days. " +
                $"The reason {_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.StaffAssignmentSuspend)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<SuspendStaffAssignmentRequest>(CommonErrors.ReasonRequired)
            .ProducesErrors(_errors);

        assignments
            .MapPost("/{assignmentId:guid}/reinstate", (
                    Guid teamId, Guid assignmentId, ReinstateStaffAssignmentRequest? request, ChangeStaffAssignmentStatusHandler handler,
                    GetStaffAssignmentHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, assignmentId, read, httpContext,
                    ifMatch => handler.ReinstateAsync(teamId, assignmentId, request, ifMatch, cancellationToken)))
            .WithName("ReinstateStaffAssignment")
            .WithSummary("Reinstate a suspended staff assignment")
            .WithDescription($"SUSPENDED → ACTIVE. The body is optional; its `reason`, when sent, {_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.StaffAssignmentReinstate)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<ReinstateStaffAssignmentRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors(_errors);

        assignments
            .MapPost("/{assignmentId:guid}/end", (
                    Guid teamId, Guid assignmentId, EndStaffAssignmentRequest request, ChangeStaffAssignmentStatusHandler handler,
                    GetStaffAssignmentHandler read, HttpContext httpContext, CancellationToken cancellationToken) =>
                HandleAsync(teamId, assignmentId, read, httpContext,
                    ifMatch => handler.EndAsync(teamId, assignmentId, request, ifMatch, cancellationToken)))
            .WithName("EndStaffAssignment")
            .WithSummary("End a staff assignment")
            .WithDescription(
                "ACTIVE or SUSPENDED → ENDED (final). `endReason` is RELEASED, TRANSFERRED_OUT, CONTRACT_EXPIRED, RETIRED, " +
                "OTHER or ADDED_IN_ERROR (a staff assignment has no loan: LOAN_RETURNED is refused); `endDate` is the last " +
                "day in the role (the tenant's today when left out), on or after the start and not after today, else " +
                "STAFF_ASSIGNMENT_DATES_INVALID. Nothing is deleted: an assignment added by mistake is ended with " +
                "ADDED_IN_ERROR, which keeps it in the history but leaves it out of the same-role rule and of the staff on a " +
                "day; an ENDED assignment takes ADDED_IN_ERROR too, keeping its last day (another `endDate` is " +
                "STAFF_ASSIGNMENT_DATES_INVALID); any other end of an ENDED or void assignment is " +
                $"STAFF_ASSIGNMENT_STATUS_INVALID. `note` is needed with OTHER and {_keptNote} {_common}")
            .RequireAction(TeamOperationsActions.StaffAssignmentEnd)
            .AcceptsIfMatch()
            .ReturnsETag()
            .ValidateRequest<EndStaffAssignmentRequest>(CommonErrors.InvalidRequest)
            .ProducesErrors([.. _errors, TeamOperationsErrors.StaffAssignmentDatesInvalid]);
    }

    private static async Task<Results<Ok<StaffAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        Guid assignmentId,
        GetStaffAssignmentHandler read,
        HttpContext httpContext,
        Func<IfMatch, Task<ProblemHttpResult?>> change)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (await change(ifMatch) is { } refusal)
        {
            return refusal;
        }

        // Saved: the read is not cancelled with the request.
        var assignment = await read.HandleAsync(teamId, assignmentId, CancellationToken.None);
        assignment.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(assignment.Value);
    }
}
