using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Persistence;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Registry.Contracts.People;
using SportsPlatform.Modules.TeamOperations.Domain.StaffAssignments;
using SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments.GetStaffAssignment;

/// <summary>
/// One staff assignment of a team with its status history (S08 D17). An assignment of another team is not found under
/// this team's route (D12).
/// </summary>
public sealed class GetStaffAssignmentHandler(TeamOperationsDbContext context, IPeopleDirectory people)
{
    public async Task<Result<StaffAssignmentResponse>> HandleAsync(Guid teamId, Guid assignmentId, CancellationToken cancellationToken)
    {
        var found = await context.Set<StaffAssignment>().AsNoTracking()
            .Where(a => a.Id == assignmentId && a.TeamId == teamId)
            .Include(a => a.StatusHistory)
            .Select(a => new { Assignment = a, Version = EF.Property<uint>(a, AuditColumns.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return TeamOperationsErrors.StaffAssignmentNotFound;
        }

        var a = found.Assignment;
        var person = (await people.GetSummariesAsync([a.PersonId], cancellationToken)).Single();
        return Result.Success(new StaffAssignmentResponse(
            a.Id,
            a.TeamId,
            MemberPersonResponse.From(person),
            a.Variant,
            a.Role,
            a.StartDate,
            a.EndDate,
            a.Status,
            a.EndReason,
            a.EndNote,
            a.Source,
            [.. a.StatusHistory
                .OrderByDescending(c => c.OccurredAt).ThenByDescending(c => c.Id)
                .Select(c => new StaffAssignmentStatusChangeResponse(
                    c.Id, c.FromStatus, c.ToStatus, c.Reason, c.ActorKind, c.ActorId, c.OccurredAt))],
            found.Version));
    }
}

internal static class GetStaffAssignmentEndpoint
{
    public static void Map(IEndpointRouteBuilder assignments) => assignments
        .MapGet("/{assignmentId:guid}", HandleAsync)
        .WithName("GetStaffAssignment")
        .WithSummary("Get a staff assignment")
        .WithDescription(
            "A staff assignment of the team, whatever its status: the person (id, display name, status, age status), " +
            "variant, role, dates, status, end reason and note, source, its status history (newest first) and `version` " +
            "(also the `ETag`). An assignment of another team is STAFF_ASSIGNMENT_NOT_FOUND here.")
        .RequireAction(TeamOperationsActions.StaffAssignmentRead)
        .ReturnsETag()
        .ProducesErrors(TeamOperationsErrors.StaffAssignmentNotFound);

    private static async Task<Results<Ok<StaffAssignmentResponse>, ProblemHttpResult>> HandleAsync(
        Guid teamId,
        Guid assignmentId,
        GetStaffAssignmentHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(teamId, assignmentId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
