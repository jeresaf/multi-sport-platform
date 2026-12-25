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

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleFixture;

/// <summary><c>PUT …/fixtures/{contestId}/schedule</c> (S10 D8).</summary>
internal static class ScheduleFixtureEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapPut("/{contestId:guid}/schedule", HandleAsync)
        .WithName("ScheduleFixture")
        .WithSummary("Set a draft fixture's date, time and venue")
        .WithDescription(
            "Replaces the draft's schedule: what is null or not sent is cleared. `date` and `time` (`HH:mm`) go together and are " +
            "local to the venue's time zone, or the organisation's without a venue. A time the clocks skip that day is 422 " +
            "FIXTURE_TIME_INVALID; one they show twice is the earlier. An unknown venue is 422 FIXTURE_VENUE_NOT_FOUND, a closed " +
            "or archived one 409 FIXTURE_VENUE_UNAVAILABLE. A published fixture is 409 FIXTURE_PUBLICATION_INVALID. An archived " +
            "competition (FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. " +
            "Send `If-Match` from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the fixture changed since. Answers " +
            "the fixture as GET …/fixtures/{contestId} does.")
        .RequireAction(MatchOperationsActions.FixtureSchedule)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<ScheduleFixtureRequest>()
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.FixtureEditionNotFound, MatchOperationsErrors.ContestNotFound,
            MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
            MatchOperationsErrors.ContestConcurrencyConflict, MatchOperationsErrors.FixturePublicationInvalid,
            MatchOperationsErrors.FixtureVenueNotFound, MatchOperationsErrors.FixtureVenueUnavailable,
            MatchOperationsErrors.FixtureTimeInvalid);

    private static async Task<Results<Ok<FixtureDetailResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid contestId,
        [FromBody] JsonElement body,
        ScheduleFixtureHandler handler,
        GetFixtureHandler read,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (!StrictJsonBody.TryRead<ScheduleFixtureRequest>(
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
            return refusal.ToProblem();
        }

        // Committed: a client hanging up now changes nothing.
        var changed = await read.HandleAsync(competitionId, editionId, contestId, CancellationToken.None);
        if (changed.IsFailure)
        {
            // A generate that ran since deleted the draft.
            return changed.Error.ToProblem();
        }

        changed.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(changed.Value);
    }
}
