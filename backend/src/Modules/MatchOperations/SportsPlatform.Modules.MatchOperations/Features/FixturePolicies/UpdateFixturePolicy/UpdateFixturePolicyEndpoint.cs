using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;

namespace SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.UpdateFixturePolicy;

/// <summary><c>PUT /fixture-policies</c>.</summary>
internal static class UpdateFixturePolicyEndpoint
{
    public static void Map(IEndpointRouteBuilder policies) => policies
        .MapPut("", HandleAsync)
        .WithName("UpdateFixturePolicy")
        .WithSummary("Change the fixture rules")
        .WithDescription(
            "Replaces the organisation's fixture rules, all required; see GET. `entrantGapMinutes` is 0 to 10080 (a week) and " +
            "`venueBufferMinutes` 0 to 240. Fixtures already published stay as they are. Send `version` or `If-Match` from the " +
            "last read (0 for the defaults) to get 409 FIXTURE_POLICY_CONCURRENCY_CONFLICT if the rules changed since. Answers " +
            "the rules as GET does.")
        .RequireAction(MatchOperationsActions.FixturePolicyUpdate)
        .AcceptsIfMatch()
        .ReturnsETag()
        .ValidateRequest<UpdateFixturePolicyRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(MatchOperationsErrors.FixturePolicyConcurrencyConflict);

    private static async Task<Results<Ok<FixturePolicyResponse>, ProblemHttpResult>> HandleAsync(
        UpdateFixturePolicyRequest request, UpdateFixturePolicyHandler handler, HttpContext httpContext, CancellationToken cancellationToken)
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
