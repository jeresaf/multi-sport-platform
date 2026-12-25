using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.Modules.MatchOperations.Features.FixturePolicies.GetFixturePolicy;

/// <summary><c>GET /fixture-policies</c>.</summary>
internal static class GetFixturePolicyEndpoint
{
    public static void Map(IEndpointRouteBuilder policies) => policies
        .MapGet("", HandleAsync)
        .WithName("GetFixturePolicy")
        .WithSummary("Get the fixture rules")
        .WithDescription(
            "The organisation's fixture rules. `entrantConflict` is for two fixtures of one team that overlap or are less than " +
            "`entrantGapMinutes` apart, `venueConflict` for two at one venue less than `venueBufferMinutes` apart: REFUSE, or " +
            "WARN (allowed once confirmed). The defaults are REFUSE with 0 minutes and WARN with 15. `version` (also the " +
            "`ETag`) is 0 while the organisation has the defaults. Available while the tenant is read-only.")
        .RequireAction(MatchOperationsActions.FixturePolicyRead)
        .ReturnsETag();

    private static async Task<Ok<FixturePolicyResponse>> HandleAsync(
        GetFixturePolicyHandler handler, HttpResponse response, CancellationToken cancellationToken)
    {
        var policy = await handler.HandleAsync(cancellationToken);
        policy.SetETag(response);
        return TypedResults.Ok(policy);
    }
}
