using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using SportsPlatform.Modules.TeamOperations.Domain.PlayerMemberships;
using SportsPlatform.Modules.TeamOperations.Infrastructure;

namespace SportsPlatform.Modules.TeamOperations.Features.PlayerMemberships;

/// <summary><c>/api/admin/v1/teams/{teamId}/player-memberships</c> (S08 D17): a team's players, under the request's tenant.</summary>
internal static class PlayerMembershipsEndpoints
{
    public const string Tag = "Player memberships";

    /// <summary>The audit entity type of a player membership.</summary>
    public const string EntityType = "PlayerMembership";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup("/teams/{teamId:guid}/player-memberships").WithTags(Tag);

    public static string PathOf(Guid teamId, Guid membershipId) =>
        $"/api/admin/v1/teams/{teamId}/player-memberships/{membershipId}";
}

/// <summary>
/// The tenant's membership rules (S08 D11). T1a has only the defaults; S08-T1b reads them from
/// <c>teamops.team_policies</c>.
/// </summary>
public sealed record MembershipPolicy(MembershipConcurrency Concurrency, ShirtNumberClash ShirtNumberClash)
{
    public static readonly MembershipPolicy Default = new(MembershipConcurrency.OnePerVariant, ShirtNumberClash.Refuse);
}

/// <summary>What changes to memberships share (S08 D22): the lock.</summary>
internal static class MembershipChanges
{
    /// <summary>
    /// Holds <c>teamops.memberships:&lt;tenantId&gt;</c> until the transaction ends: a membership's create (and, from
    /// S08-T1b, update and reinstate) checks the concurrency rule and the shirt numbers and saves under it, so two
    /// requests for one person or one number queue.
    /// </summary>
    public static async Task LockAsync(TeamOperationsDbContext context, Guid tenantId, CancellationToken cancellationToken)
    {
        var key = $"teamops.memberships:{tenantId}";
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
    }
}
