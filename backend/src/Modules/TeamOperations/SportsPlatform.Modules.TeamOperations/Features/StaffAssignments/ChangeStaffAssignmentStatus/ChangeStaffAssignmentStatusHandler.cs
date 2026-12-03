using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actors;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Auditing;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.ChangeStaffAssignmentStatus;

/// <summary>
/// Suspends, reinstates and ends a staff assignment (S08 D10, as D5): the status-history row and the audit entry commit
/// together. An assignment of another team is not found under this team's route (D12); a move the status doesn't allow is
/// <c>STAFF_ASSIGNMENT_STATUS_INVALID</c>; the version guards the change (<c>STAFF_ASSIGNMENT_CONCURRENCY_CONFLICT</c>).
/// None takes the staff lock (D22): none takes a place another request could want.
/// </summary>
public sealed class ChangeStaffAssignmentStatusHandler(
    TeamOperationsDbContext context,
    TenantToday tenantToday,
    ICurrentActor actor,
    AuditScope audit,
    TimeProvider timeProvider)
{
    /// <summary>Null when saved; otherwise the refusal.</summary>
    public Task<ProblemHttpResult?> SuspendAsync(
        Guid teamId, Guid assignmentId, SuspendStaffAssignmentRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason!.Trim();
        audit.Describe(StaffAssignmentsEndpoints.EntityType, assignmentId, reason);
        return ChangeAsync(
            teamId, assignmentId, request.Version, ifMatch,
            (assignment, now) => Task.FromResult(Refusal(assignment.Suspend(reason, actor, now))),
            cancellationToken);
    }

    /// <inheritdoc cref="SuspendAsync"/>
    public Task<ProblemHttpResult?> ReinstateAsync(
        Guid teamId, Guid assignmentId, ReinstateStaffAssignmentRequest? request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        var reason = string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim();
        audit.Describe(StaffAssignmentsEndpoints.EntityType, assignmentId, reason);
        return ChangeAsync(
            teamId, assignmentId, request?.Version, ifMatch,
            (assignment, now) => Task.FromResult(Refusal(assignment.Reinstate(reason, actor, now))),
            cancellationToken);
    }

    /// <summary>
    /// Ends the assignment on <c>endDate</c> (the tenant's today when left out), or voids an ended one with
    /// <c>ADDED_IN_ERROR</c> (keeping its last day): a day after today, or before the start, is
    /// <c>STAFF_ASSIGNMENT_DATES_INVALID</c> on <c>endDate</c>. The end reason and date are the audit entry's metadata,
    /// the note its reason.
    /// </summary>
    public Task<ProblemHttpResult?> EndAsync(
        Guid teamId, Guid assignmentId, EndStaffAssignmentRequest request, IfMatch ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var endReason = request.EndReason!.Value;
        audit.Describe(StaffAssignmentsEndpoints.EntityType, assignmentId, note);
        return ChangeAsync(
            teamId, assignmentId, request.Version, ifMatch,
            async (assignment, now) =>
            {
                // As players: an ended assignment is STATUS_INVALID whatever the date, unless the request voids it.
                if (!assignment.IsOpen)
                {
                    if (endReason != MembershipEndReason.AddedInError)
                    {
                        return TeamOperationsErrors.StaffAssignmentStatusInvalid.ToProblem();
                    }

                    if (request.EndDate is { } sent && sent != assignment.EndDate)
                    {
                        return new FieldRefusal(TeamOperationsErrors.StaffAssignmentDatesInvalid, "endDate").ToProblem();
                    }

                    var voided = assignment.Void(note, actor, now);
                    if (voided.IsFailure)
                    {
                        return voided.Error.ToProblem();
                    }

                    audit.Describe(metadata: new MembershipEndAuditMetadata(endReason, assignment.EndDate!.Value));
                    return null;
                }

                var today = await tenantToday.GetAsync(cancellationToken);
                var endDate = request.EndDate ?? today;
                if (endDate > today)
                {
                    return new FieldRefusal(TeamOperationsErrors.StaffAssignmentDatesInvalid, "endDate").ToProblem();
                }

                var ended = assignment.End(new StaffAssignmentEnding(endDate, endReason, note), actor, now);
                if (ended.IsFailure)
                {
                    return ended.Error.Code == TeamOperationsErrors.StaffAssignmentDatesInvalid.Code
                        ? new FieldRefusal(ended.Error, "endDate").ToProblem()
                        : ended.Error.ToProblem();
                }

                audit.Describe(metadata: new MembershipEndAuditMetadata(endReason, endDate));
                return null;
            },
            cancellationToken);
    }

    private static ProblemHttpResult? Refusal(Result result) => result.IsFailure ? result.Error.ToProblem() : null;

    private async Task<ProblemHttpResult?> ChangeAsync(
        Guid teamId,
        Guid assignmentId,
        uint? version,
        IfMatch ifMatch,
        Func<StaffAssignment, DateTimeOffset, Task<ProblemHttpResult?>> change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ifMatch);
        var assignment = await context.Set<StaffAssignment>()
            .Include(a => a.StatusHistory)
            .SingleOrDefaultAsync(a => a.Id == assignmentId && a.TeamId == teamId, cancellationToken);
        if (assignment is null)
        {
            return TeamOperationsErrors.StaffAssignmentNotFound.ToProblem();
        }

        if (!RowVersion.IsSatisfied(context.Entry(assignment).Property<uint>(AuditColumns.Version).CurrentValue, version, ifMatch))
        {
            return TeamOperationsErrors.StaffAssignmentConcurrencyConflict.ToProblem();
        }

        if (await change(assignment, timeProvider.GetUtcNow()) is { } refusal)
        {
            return refusal;
        }

        var saved = await context.SaveChangesResultAsync(cancellationToken);
        return saved.IsFailure ? saved.Error.ToProblem() : null;
    }
}
