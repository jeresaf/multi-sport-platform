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
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GetFixture;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.RescheduleFixture;

/// <summary><c>POST …/fixtures/{contestId}/reschedule</c> (S10 D13).</summary>
internal static class RescheduleFixtureEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapPost("/{contestId:guid}/reschedule", HandleAsync)
        .WithName("RescheduleFixture")
        .WithSummary("Reschedule a published fixture")
        .WithDescription(
            "Moves a published fixture that hasn't started, or puts a postponed one back on, to `date` and `time` (`HH:mm`), local to the venue's time zone, or the " +
            "organisation's without a venue; the past is allowed, as a correction. Send the whole schedule: without `venueId` " +
            "the venue is to be confirmed. It adds a schedule version with `reason` (1–500 characters, never public, no personal " +
            "data) and `publicNote` (up to 200, what fans may read); earlier versions stay. The same time and venue is 422 " +
            "FIXTURE_SCHEDULE_UNCHANGED, but a postponed fixture can go back to its last time; its status change has the same " +
            "reason and note. A cancelled one is 409 CONTEST_STATUS_INVALID. Conflicts with the tenant's published fixtures: any REFUSE is 409 FIXTURE_CONFLICT, " +
            "WARN ones are 422 FIXTURE_CONFLICT_REVIEW_REQUIRED until `conflictsReviewed` is true; both list them in " +
            "`conflicts`. Times and venues are checked as for a draft (FIXTURE_TIME_INVALID, FIXTURE_VENUE_NOT_FOUND, " +
            "FIXTURE_VENUE_UNAVAILABLE), but a fixture can keep a venue closed since: that is a WARN. A draft is 409 FIXTURE_PUBLICATION_INVALID: change it directly. An archived competition " +
            "(FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. Send " +
            "`If-Match` from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the fixture changed since. Answers the " +
            "fixture as GET …/fixtures/{contestId} does.")
        .RequireAction(MatchOperationsActions.FixtureReschedule)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<RescheduleFixtureRequest>()
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(
            CommonErrors.InvalidRequest, CommonErrors.ReasonRequired, MatchOperationsErrors.FixtureEditionNotFound,
            MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestConcurrencyConflict,
            MatchOperationsErrors.FixturePublicationInvalid, MatchOperationsErrors.ContestStatusInvalid,
            MatchOperationsErrors.FixtureVenueNotFound, MatchOperationsErrors.FixtureVenueUnavailable,
            MatchOperationsErrors.FixtureTimeInvalid, MatchOperationsErrors.FixtureScheduleUnchanged,
            MatchOperationsErrors.FixtureConflict, MatchOperationsErrors.FixtureConflictReviewRequired)
        .ProducesProblem<FixtureConflictProblem>(StatusCodes.Status409Conflict)
        .ProducesProblem<FixtureConflictProblem>(StatusCodes.Status422UnprocessableEntity);

    private static async Task<Results<Ok<FixtureDetailResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid contestId,
        [FromBody] JsonElement body,
        RescheduleFixtureHandler handler,
        GetFixtureHandler read,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (!StrictJsonBody.TryRead<RescheduleFixtureRequest>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        if (await handler.HandleAsync(competitionId, editionId, contestId, request, ifMatch, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // Committed: a client hanging up now changes nothing.
        var changed = await read.HandleAsync(competitionId, editionId, contestId, CancellationToken.None);
        changed.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(changed.Value);
    }
}
