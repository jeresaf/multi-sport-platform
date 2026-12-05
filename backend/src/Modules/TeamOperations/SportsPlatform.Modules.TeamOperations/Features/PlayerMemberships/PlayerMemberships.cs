using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

/// <summary>
/// <c>/api/admin/v1/teams/{teamId}/player-memberships</c> (S08 D17): a team's players, under the request's tenant; scoped by
/// the team, so its team manager holds the actions there (D14).
/// </summary>
internal static class PlayerMembershipsEndpoints
{
    public const string Tag = "Player memberships";

    /// <summary>The audit entity type of a player membership.</summary>
    public const string EntityType = "PlayerMembership";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/teams/{teamId:guid}/player-memberships").WithTags(Tag)
            .ScopedBy(AssignmentScope.Team, "teamId");

    public static string PathOf(Guid teamId, Guid membershipId) =>
        $"/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}";
}

/// <summary>
/// The tenant's membership rules (S08 D11): its <c>teamops.team_policies</c> row, or <see cref="Default"/> without one
/// (<see cref="MembershipRules.GetPolicyAsync"/>).
/// </summary>
public sealed record MembershipPolicy(MembershipConcurrency Concurrency, ShirtNumberClash ShirtNumberClash)
{
    public static readonly MembershipPolicy Default = new(MembershipConcurrency.OnePerVariant, ShirtNumberClash.Refuse);
}

/// <summary>What changes to memberships share (S08 D22): the lock.</summary>
internal static class MembershipChanges
{
    /// <summary>
    /// Holds <c>teamops.memberships:&lt;tenantId&gt;</c> until the transaction ends: a membership's create and update
    /// check the concurrency rule and the shirt numbers and save under it, so two requests for one person or one number
    /// queue (reinstate takes nothing a suspended member didn't hold: no lock, owner S08-T1b).
    /// </summary>
    public static async Task LockAsync(TeamOperationsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"teamops.memberships:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
