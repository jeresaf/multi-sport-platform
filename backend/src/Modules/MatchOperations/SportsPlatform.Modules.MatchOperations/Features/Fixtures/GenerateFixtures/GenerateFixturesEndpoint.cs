using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.GenerateFixtures;

/// <summary><c>POST …/fixtures/generate</c> (S10 D4).</summary>
internal static class GenerateFixturesEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) =>
        fixtures.MapPost("/generate", async Task<Results<Ok<GenerateFixturesResponse>, ProblemHttpResult>> (
                Guid competitionId, Guid editionId, GenerateFixturesHandler handler, CancellationToken cancellationToken) =>
            {
                var generated = await handler.HandleAsync(competitionId, editionId, cancellationToken);
                return generated.IsSuccess ? TypedResults.Ok(generated.Value) : generated.Error.ToProblem();
            })
            .WithName("GenerateFixtures")
            .WithSummary("Generate draft fixtures")
            .WithDescription(
                "Creates a draft fixture for each pairing of the edition's published structure that has none yet (a cancelled " +
                "fixture counts as one); a bye makes none. A side whose entrant isn't known yet names the pairing whose winner or loser takes " +
                "it. Drafts of an earlier draw, manual ones too, are deleted first: `removedGenerated` and `removedManual` count " +
                "them, and `created` the new ones. Running it again on the same draw changes nothing. Refused: an edition of " +
                "another competition (FIXTURE_EDITION_NOT_FOUND), an archived competition (409 FIXTURE_COMPETITION_ARCHIVED), a " +
                "cancelled edition (409 FIXTURE_EDITION_STATUS_INVALID) and a structure that isn't published (409 " +
                "FIXTURE_STRUCTURE_NOT_PUBLISHED). No body and no If-Match.")
            .RequireAction(MatchOperationsActions.FixtureGenerate)
            .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
            .ProducesErrors(
                MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
                MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.FixtureStructureNotPublished,
                MatchOperationsErrors.ContestConcurrencyConflict);
}
