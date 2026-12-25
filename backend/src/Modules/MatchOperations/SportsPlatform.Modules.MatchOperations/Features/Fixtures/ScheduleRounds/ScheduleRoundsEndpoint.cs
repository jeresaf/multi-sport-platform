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

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ScheduleRounds;

/// <summary><c>POST …/fixtures/schedule</c> (S10 D8).</summary>
internal static class ScheduleRoundsEndpoint
{
    public static void Map(IEndpointRouteBuilder fixtures) => fixtures
        .MapPost("/schedule", HandleAsync)
        .WithName("ScheduleFixtureRounds")
        .WithSummary("Set the dates, times and venues of many rounds' draft fixtures")
        .WithDescription(
            "Dates the drafts of the published structure in rounds `fromRound` to `toRound` of a stage: the first round on " +
            "`firstDate`, each next one `intervalDays` (1–60) later. `venue` is HOME (the home team's home venue), KEEP (the one " +
            "each fixture has, even if it has closed since) or VENUE (`venueId` for all). Fixtures of a round at one venue take `kickOffs` (1–12 times as " +
            "`HH:mm`, earliest first, local to the venue) in turn, skipping those another fixture of the edition has there that " +
            "day; past the last they share it. Fixtures without a venue all take the first. Without `overwrite`, drafts that " +
            "have a date are left alone and counted in `alreadyDated`. `withoutHomeVenue` lists, for HOME, the fixtures that got " +
            "no venue: a side not known yet, or a home team without an open home venue. Published fixtures never change. All or " +
            "nothing: a time the clocks skip is 422 FIXTURE_TIME_INVALID. A stage or round the structure doesn't have is 422 " +
            "FIXTURE_ROUND_NOT_FOUND; without a published structure it is 409 FIXTURE_STRUCTURE_NOT_PUBLISHED. No If-Match.")
        .RequireAction(MatchOperationsActions.FixtureSchedule)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<ScheduleRoundsRequest>()
        .ProducesErrors(
            CommonErrors.InvalidRequest, MatchOperationsErrors.FixtureEditionNotFound,
            MatchOperationsErrors.FixtureCompetitionArchived, MatchOperationsErrors.FixtureEditionStatusInvalid,
            MatchOperationsErrors.FixtureStructureNotPublished, MatchOperationsErrors.FixtureRoundNotFound,
            MatchOperationsErrors.FixtureVenueNotFound, MatchOperationsErrors.FixtureVenueUnavailable,
            MatchOperationsErrors.FixtureTimeInvalid, MatchOperationsErrors.ContestConcurrencyConflict);

    private static async Task<Results<Ok<ScheduleRoundsResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        [FromBody] JsonElement body,
        ScheduleRoundsHandler handler,
        IOptions<HttpJsonOptions> json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!StrictJsonBody.TryRead<ScheduleRoundsRequest>(
                body, json.Value.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        var (response, refusal) = await handler.HandleAsync(competitionId, editionId, request, cancellationToken);
        return refusal is not null ? refusal.ToProblem() : TypedResults.Ok(response!);
    }
}
