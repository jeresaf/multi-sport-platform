using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.Modules.SportsConfiguration.Features.Sports.ListPublicSports;

internal static class ListPublicSportsEndpoint
{
    /// <summary>As the reference lists: configuration changes only with a release.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    public static void Map(IEndpointRouteBuilder publicApi) => SportEndpoints.Group(publicApi)
        .MapGet("/", HandleAsync)
        .WithName("ListPublicSports")
        .WithSummary("List sport names")
        .WithDescription(
            "The code and name of every published sport variant, ordered by name, then code: the names of the variant codes " +
            "in the other public reads. The same on every host; it doesn't say which sports an organisation uses. Cacheable " +
            "for an hour; send the `ETag` back as `If-None-Match` to get 304.");

    private static async Task<CacheableJson<ListPublicSportsResponse>> HandleAsync(
        ListPublicSportsHandler handler, CancellationToken cancellationToken) =>
        CacheableJson.Ok(await handler.HandleAsync(cancellationToken), MaxAge);
}
