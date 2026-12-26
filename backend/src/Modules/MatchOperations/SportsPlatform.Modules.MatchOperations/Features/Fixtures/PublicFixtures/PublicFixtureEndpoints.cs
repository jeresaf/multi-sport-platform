using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.ListFixtures;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublicFixtures;

/// <summary>
/// <c>GET /api/public/v1/fixtures</c> (S10 D21): the tenant comes from the request host. HTTP caches may keep it for a
/// minute, as the other public reads.
/// </summary>
internal static class PublicFixtureEndpoints
{
    public const string Tag = "Public fixtures";

    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    public static void Map(IEndpointRouteBuilder publicApi) => publicApi
        .MapGroup("/fixtures").WithTags(Tag)
        .MapGet("", ListAsync)
        .WithName("ListPublicFixtures")
        .WithSummary("List fixtures on the public site")
        .WithDescription(
            "The published fixtures of the tenant whose site this host serves, but for archived competitions', by day, start and " +
            "ID. Two ways to ask, which don't mix. By day: `date` (YYYY-MM-DD, the tenant's today without it) answers every " +
            "fixture of that day, each on the day of its own time zone, with the nearest days that have fixtures in `day`. By " +
            "`editionId`, `teamId` or both: a page of `limit` (1–100, 50), between the days `from` and `to` (both included). " +
            "`variant` keeps fixtures of that sport variant either way. An unknown edition or team, or an archived team, has " +
            "none. A side is a team, named as on the fixture's day, or the pairing whose winner or loser takes the place. A " +
            "postponed fixture has no `startsAt` and stays on the last day it had, with that start in `previousStartsAt`. " +
            "`rescheduled` marks one moved since it was published, with its earlier start in `previousStartsAt` when that " +
            "changed. `publicNote` is the note of its latest change. An archived team or venue keeps its name but has no `slug`. " +
            "Cacheable for a minute.")
        .RequirePublicTenant()
        .ValidateRequest<ListPublicFixturesRequest>(CommonErrors.InvalidQuery)
        .DocumentsQueryUuid("editionId")
        .DocumentsQueryUuid("teamId")
        .DocumentsQueryInteger("limit", 1, ListFixturesRequest.MaxLimit, ListFixturesRequest.DefaultLimit);

    private static async Task<CacheableJson<ListPublicFixturesResponse>> ListAsync(
        [AsParameters] ListPublicFixturesRequest request,
        ListPublicFixturesHandler handler,
        CancellationToken cancellationToken) =>
        CacheableJson.Ok(await handler.HandleAsync(request.ToQuery(), cancellationToken), MaxAge);
}
