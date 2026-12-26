using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.Competitions.Features.Competitions.ListCompetitions;

namespace SportsPlatform.Modules.Competitions.Features.Competitions.PublicCompetitions;

/// <summary>
/// <c>GET /api/public/v1/competitions</c> and <c>…/{idOrSlug}</c> (S10 D21): the tenant comes from the request host. HTTP
/// caches may keep both for a minute, as Registry's public reads.
/// </summary>
internal static class PublicCompetitionEndpoints
{
    public const string Tag = "Public competitions";

    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    public static void Map(IEndpointRouteBuilder publicApi)
    {
        var competitions = publicApi.MapGroup("/competitions").WithTags(Tag);

        competitions
            .MapGet("", ListAsync)
            .WithName("ListPublicCompetitions")
            .WithSummary("List competitions on the public site")
            .WithDescription(
                "The competitions of the tenant whose site this host serves, sorted by name (ignoring case, accents and " +
                "punctuation), then ID: those that aren't archived and have an edition that has left draft. `variant` keeps " +
                "competitions of that sport variant. `limit` is 1–100 (25). `logo` holds the public asset route's paths (null " +
                "without one). Cacheable for a minute.")
            .RequirePublicTenant()
            .ValidateRequest<ListPublicCompetitionsRequest>(CommonErrors.InvalidQuery)
            .DocumentsQueryInteger("limit", 1, ListCompetitionsRequest.MaxLimit, ListCompetitionsRequest.DefaultLimit);

        competitions
            .MapGet("/{idOrSlug}", GetAsync)
            .WithName("GetPublicCompetition")
            .WithSummary("Get a competition on the public site")
            .WithDescription(
                "A competition of the tenant whose site this host serves, by ID or slug, with its public editions, the latest " +
                "start first. An edition is public once it has left draft; one cancelled as a draft never was. An archived " +
                "competition, or one without a public edition, is COMPETITION_NOT_FOUND. Cacheable for a minute; send the " +
                "`ETag` back as `If-None-Match` to get 304.")
            .RequirePublicTenant()
            .ProducesErrors(CompetitionsErrors.CompetitionNotFound);
    }

    private static async Task<CacheableJson<ListPublicCompetitionsResponse>> ListAsync(
        [AsParameters] ListPublicCompetitionsRequest request,
        PublicCompetitionsHandler handler,
        CancellationToken cancellationToken) =>
        CacheableJson.Ok(await handler.ListAsync(request.ToQuery(), cancellationToken), MaxAge);

    private static async Task<Results<CacheableJson<PublicCompetitionResponse>, ProblemHttpResult>> GetAsync(
        string idOrSlug, PublicCompetitionsHandler handler, CancellationToken cancellationToken)
    {
        var competition = await handler.GetAsync(idOrSlug, cancellationToken);
        if (competition.IsFailure)
        {
            return competition.Error.ToProblem();
        }

        return CacheableJson.Ok(competition.Value, MaxAge);
    }
}
