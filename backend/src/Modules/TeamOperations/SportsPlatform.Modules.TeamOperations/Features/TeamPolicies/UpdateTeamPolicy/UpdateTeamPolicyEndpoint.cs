using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.TeamOperations.Features.TeamPolicies.UpdateTeamPolicy;

internal static class UpdateTeamPolicyEndpoint
{
    public static void Map(IEndpointRouteBuilder policies) => policies
        .MapPut("", HandleAsync)
        .WithName("UpdateTeamPolicy")
        .WithSummary("Change the team rules")
        .WithDescription(
            "Replaces the tenant's team rules: `membershipConcurrency` (ONE_PER_VARIANT or ANY) and `shirtNumberClash` " +
            "(REFUSE or WARN), both required; see GET. They apply to later requests only: memberships recorded under the " +
            "old rules stay. Send `version` or `If-Match` from the last read (0 for the defaults) to get 409 " +
            "TEAM_POLICY_CONCURRENCY_CONFLICT if the rules changed since. Answers the rules as GET does.")
        .RequireAction(TeamOperationsActions.TeamPolicyUpdate)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<UpdateTeamPolicyRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(TeamOperationsErrors.TeamPolicyConcurrencyConflict);

    private static async Task<Results<Ok<TeamPolicyResponse>, ProblemHttpResult>> HandleAsync(
        UpdateTeamPolicyRequest request, UpdateTeamPolicyHandler handler, HttpContext httpContext, CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        var result = await handler.HandleAsync(request, ifMatch, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(result.Value);
    }
}
