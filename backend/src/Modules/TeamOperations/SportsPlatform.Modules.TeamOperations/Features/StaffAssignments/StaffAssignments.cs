using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.StaffAssignments;

/// <summary><c>/api/admin/v1/teams/{teamId}/staff-assignments</c> (S08 D10, D17): a team's staff, under the request's tenant.</summary>
internal static class StaffAssignmentsEndpoints
{
    public const string Tag = "Staff assignments";

    /// <summary>The audit entity type of a staff assignment.</summary>
    public const string EntityType = "StaffAssignment";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/teams/{teamId:guid}/staff-assignments").WithTags(Tag)
            .ScopedBy(AssignmentScope.Team, "teamId");

    public static string PathOf(Guid teamId, Guid assignmentId) =>
        $"/api/admin/v1/teams/{teamId}/staff-assignments/{assignmentId}";
}

/// <summary>What changes to staff assignments share (S08 D22): the lock.</summary>
internal static class StaffChanges
{
    /// <summary>
    /// Holds <c>teamops.staff:&lt;tenantId&gt;</c> until the transaction ends: a create checks the same-role rule and
    /// saves under it, so two requests for one person and role queue. Suspend, reinstate and end take a place no one
    /// else could want: no lock (as player memberships, owner S08-T1b).
    /// </summary>
    public static async Task LockAsync(TeamOperationsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"teamops.staff:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
