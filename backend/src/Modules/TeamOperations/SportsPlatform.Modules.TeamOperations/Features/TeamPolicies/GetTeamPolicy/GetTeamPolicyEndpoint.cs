using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.GetTeamPolicy;

internal static class GetTeamPolicyEndpoint
{
    public static void Map(IEndpointRouteBuilder policies) => policies
        .MapGet("", HandleAsync)
        .WithName("GetTeamPolicy")
        .WithSummary("Get the team rules")
        .WithDescription(
            "The tenant's team rules. `membershipConcurrency`: ONE_PER_VARIANT (the default: a person has one open " +
            "membership per variant and, besides it, one open loan) or ANY (only two memberships in one team are refused). " +
            "`shirtNumberClash`: REFUSE (the default: a number another open member of the team wears is refused) or WARN " +
            "(allowed once confirmed with `shirtNumberReviewed`). `version` (also the `ETag`) is 0 while the tenant has " +
            "the defaults.")
        .RequireAction(TeamOperationsActions.TeamPolicyRead)
        .ReturnsETag();

    private static async Task<Ok<TeamPolicyResponse>> HandleAsync(
        GetTeamPolicyHandler handler, HttpResponse response, CancellationToken cancellationToken)
    {
        var policy = await handler.HandleAsync(cancellationToken);
        policy.SetETag(response);
        return TypedResults.Ok(policy);
    }
}
