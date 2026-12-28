using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace SportsPlatform.Modules.MatchOperations.Features.Contests;

/// <summary><c>/api/admin/v1/contests/{contestId}</c> (S11 D2): one published contest, the door of every role that reaches it.</summary>
internal static class ContestsEndpoints
{
    /// <summary>The route value every route is scoped by.</summary>
    public const string ContestIdRouteValue = "contestId";

    public static RouteGroupBuilder Group(IEndpointRouteBuilder admin) =>
        admin.MapGroup($"/contests/{{{ContestIdRouteValue}:guid}}").WithTags("Contests");
}
