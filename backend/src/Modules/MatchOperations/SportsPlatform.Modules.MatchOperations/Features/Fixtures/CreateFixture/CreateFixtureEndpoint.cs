using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GetFixture;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.CreateFixture;

/// <summary><c>POST …/fixtures</c> (S10 D7).</summary>
internal static class CreateFixtureEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapPost("", HandleAsync)
        .WithName("CreateFixture")
        .WithSummary("Add a replacement or an extra fixture")
        .WithDescription(
            "Adds an undated draft (`source` MANUAL). With `pairingId` alone it replaces that pairing's cancelled fixture, with the " +
            "same sides and place: 409 FIXTURE_PAIRING_IN_USE unless the pairing has had fixtures and all are cancelled, 422 " +
            "FIXTURE_ROUND_NOT_FOUND for one that isn't of the published structure or is a bye. Otherwise it is an extra fixture " +
            "(no `pairingCode`), last in the round `roundId`, between two different approved entrants. It counts in the table like any other fixture. The structure must be published (409 " +
            "FIXTURE_STRUCTURE_NOT_PUBLISHED) and have the round (422 FIXTURE_ROUND_NOT_FOUND), in a LEAGUE stage (422 " +
            "FIXTURE_STAGE_INVALID: another stage's fixtures are its bracket's). One entrant twice, or a registration that isn't " +
            "approved in this edition, is 422 FIXTURE_ENTRANT_INVALID. An archived competition (FIXTURE_COMPETITION_ARCHIVED) and " +
            "a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no fixture. Answers the fixture as GET " +
            "…/fixtures/{contestId} does.")
        .RequireAction(MatchOperationsActions.FixtureCreate)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .ReturnsETag()
        .ValidateRequest<CreateFixtureRequest>(CommonErrors.InvalidRequest)
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.ContestNotFound,
            MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
            MatchOperationsErrors.FixtureStructureNotPublished, MatchOperationsErrors.ContestConcurrencyConflict,
            MatchOperationsErrors.FixtureRoundNotFound, MatchOperationsErrors.FixtureStageInvalid,
            MatchOperationsErrors.FixtureEntrantInvalid, MatchOperationsErrors.FixturePairingInUse);

    private static async Task<Results<Created<FixtureDetailResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        CreateFixtureRequest request,
        CreateFixtureHandler handler,
        GetFixtureHandler read,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var (contestId, refusal) = await handler.HandleAsync(competitionId, editionId, request, cancellationToken);
        if (refusal is not null)
        {
            return refusal.ToProblem();
        }

        // Committed: a client hanging up now changes nothing.
        var created = await read.HandleAsync(competitionId, editionId, contestId, CancellationToken.None);
        if (created.IsFailure)
        {
            // Someone deleted the draft since.
            return created.Error.ToProblem();
        }

        created.Value.SetETag(response);
        return TypedResults.Created(FixturesEndpoints.PathOf(competitionId, editionId, contestId), created.Value);
    }
}
