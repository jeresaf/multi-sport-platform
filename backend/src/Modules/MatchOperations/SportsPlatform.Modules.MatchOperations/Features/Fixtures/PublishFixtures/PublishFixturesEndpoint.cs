using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SportsPlatform.BuildingBlocks.Actions;
using SportsPlatform.BuildingBlocks.Api;
using SportsPlatform.BuildingBlocks.Results;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.PublishFixtures;

/// <summary><c>POST …/fixtures/publish</c> (S10 D12).</summary>
internal static class PublishFixturesEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapPost("/publish", HandleAsync)
        .WithName("PublishFixtures")
        .WithSummary("Publish draft fixtures")
        .WithDescription(
            "Publishes the edition's drafts: those of `contestIds`, or of `stageId` and `roundIds` (either or both), or all of " +
            "them with an empty object. Each gets schedule version 1; from then on its schedule changes only by a reschedule, and " +
            "it is never a draft again. A venue isn't needed, a date and time are (422 FIXTURE_NOT_SCHEDULED, with the " +
            "undated ones in `fixtures`). Drafts that name a removed entrant are left out and listed in `withRemovedEntrant`; " +
            "the rest is all or nothing. Conflicts with each other and with the tenant's published fixtures: any REFUSE is 409 " +
            "FIXTURE_CONFLICT, WARN ones are 422 FIXTURE_CONFLICT_REVIEW_REQUIRED until `conflictsReviewed` is true; both list " +
            "them in `conflicts`. The edition is in registration or in progress (FIXTURE_EDITION_STATUS_INVALID), and " +
            "its published structure is the one the drafts came from (409 FIXTURE_STRUCTURE_CHANGED). An ID in `contestIds` that isn't " +
            "the edition's is CONTEST_NOT_FOUND, a published one 409 FIXTURE_PUBLICATION_INVALID; a stage or round the structure " +
            "doesn't have is 422 FIXTURE_ROUND_NOT_FOUND. With no drafts left it answers `published` 0. No If-Match.")
        .RequireAction(MatchOperationsActions.FixturePublish)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<PublishFixturesRequest>()
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.ContestNotFound,
            MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
            MatchOperationsErrors.FixtureStructureChanged, MatchOperationsErrors.FixturePublicationInvalid,
            MatchOperationsErrors.FixtureRoundNotFound, MatchOperationsErrors.FixtureNotScheduled,
            MatchOperationsErrors.FixtureConflict, MatchOperationsErrors.FixtureConflictReviewRequired,
            MatchOperationsErrors.ContestConcurrencyConflict)
        .ProducesProblem<FixtureConflictProblem>(StatusCodes.Status409Conflict)
        .ProducesProblem<PublishFixturesUnprocessableProblem>(StatusCodes.Status422UnprocessableEntity);

    private static async Task<Results<Ok<PublishFixturesResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [FromBody] JsonElement body,
        PublishFixturesHandler handler,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!StrictJsonBody.TryRead<PublishFixturesRequest>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        var (response, refusal) = await handler.HandleAsync(competitionId, editionId, request, cancellationToken);
        return refusal is not null ? refusal : TypedResults.Ok(response!);
    }
}
