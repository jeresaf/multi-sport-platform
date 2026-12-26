using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Domain;
using SportsPlatform.Modules.MatchOperations.Infrastructure;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.GetFixture;

/// <summary>One fixture of an edition (<c>fixture.read</c>, S10 D19).</summary>
public sealed class GetFixtureHandler(MatchOperationsDbContext context, FixtureReader reader)
{
    public async Task<Result<FixtureDetailResponse>> HandleAsync(
        Guid competitionId, Guid editionId, Guid contestId, CancellationToken cancellationToken)
    {
        if (await reader.FindEditionAsync(competitionId, editionId, cancellationToken) is not { } edition)
        {
            return MatchOperationsErrors.FixtureEditionNotFound;
        }

        var found = await reader.ReadAsync(
            edition, context.Set<Contest>().Where(c => c.Id == contestId && c.EditionId == editionId), cancellationToken);
        return found.Count == 0
            ? MatchOperationsErrors.ContestNotFound
            : Result.Success(FixtureDetailResponse.Of(
                found[0],
                await reader.VersionsAsync(contestId, cancellationToken),
                await reader.StatusChangesAsync(contestId, cancellationToken)));
    }
}

/// <summary><c>GET …/fixtures/{contestId}</c>.</summary>
internal static class GetFixtureEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapGet("/{contestId:guid}", HandleAsync)
        .WithName("GetFixture")
        .WithSummary("Get a fixture")
        .WithDescription(
            "One fixture of the edition, as the list gives it, with its `version` (also the `ETag`) and, once published, every version " +
            "of its schedule in `scheduleVersions` and every change of its status in `statusChanges`, newest first. A postponed fixture has " +
            "no `schedule`. An edition of another " +
            "competition is FIXTURE_EDITION_NOT_FOUND, a fixture of another edition CONTEST_NOT_FOUND. Available while the " +
            "tenant is read-only.")
        .RequireAction(MatchOperationsActions.FixtureRead)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ProducesErrors(MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.ContestNotFound);

    private static async Task<Results<Ok<FixtureDetailResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId, Guid editionId, Guid contestId, GetFixtureHandler handler, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(competitionId, editionId, contestId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        result.Value.SetETag(response);
        return TypedResults.Ok(result.Value);
    }
}
