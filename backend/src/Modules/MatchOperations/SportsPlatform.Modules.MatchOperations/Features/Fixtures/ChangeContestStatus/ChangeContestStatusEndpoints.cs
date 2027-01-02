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
using SportsPlatform.Modules.MatchOperations.Contracts.Fixtures;
using SportsPlatform.Modules.MatchOperations.Features.Fixtures.GetFixture;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace SportsPlatform.Modules.MatchOperations.Features.Fixtures.ChangeContestStatus;

/// <summary><c>POST …/fixtures/{contestId}/postpone</c> and <c>…/cancel</c> (S10 D14).</summary>
internal static class ChangeContestStatusEndpoints
{
    private const string _shared =
        " Kept with `reason` (1–500 characters, never public, no personal data) and `publicNote` (up to 200, what fans may read). " +
        "Any other status is 409 CONTEST_STATUS_INVALID, a draft 409 FIXTURE_PUBLICATION_INVALID. An archived competition " +
        "(FIXTURE_COMPETITION_ARCHIVED) and a cancelled edition (FIXTURE_EDITION_STATUS_INVALID) take no change. Send `If-Match` " +
        "from the last read to get 409 CONTEST_CONCURRENCY_CONFLICT if the fixture changed since. Answers the fixture as GET " +
        "…/fixtures/{contestId} does.";

    public static void Map(IEndpointRouteBuilder fixtures)
    {
        Describe(
            fixtures.MapPost("/{contestId:guid}/postpone", Move(ContestStatus.Postponed)),
            "PostponeFixture",
            "Postpone a published fixture",
            "A fixture that hasn't started, or is delayed, has no date until it is rescheduled; its last one stays in `scheduleVersions`.",
            MatchOperationsActions.ContestPostpone);
        Describe(
            fixtures.MapPost("/{contestId:guid}/cancel", Move(ContestStatus.Cancelled)),
            "CancelFixture",
            "Cancel a published fixture",
            "A fixture that hasn't started, or is delayed or postponed, is off for good. Once every fixture of its pairing is cancelled, POST " +
            "…/fixtures adds a replacement.",
            MatchOperationsActions.ContestCancel);
    }

    private static void Describe(RouteHandlerBuilder route, string name, string summary, string description, ActionDefinition action) => route
        .WithName(name)
        .WithSummary(summary)
        .WithDescription(description + _shared)
        .RequireAction(action)
        .ScopedBy(AssignmentScope.Competition, FixturesEndpoints.CompetitionIdRouteValue)
        .AcceptsStrictJson<ChangeContestStatusRequest>()
        .AcceptsIfMatch()
        .ReturnsETag()
        .ProducesErrors(
            CommonErrors.InvalidRequest, CommonErrors.ReasonRequired, MatchOperationsErrors.FixtureEditionNotFound,
            MatchOperationsErrors.ContestNotFound, MatchOperationsErrors.FixtureCompetitionArchived,
            MatchOperationsErrors.FixtureEditionStatusInvalid, MatchOperationsErrors.ContestConcurrencyConflict,
            MatchOperationsErrors.FixturePublicationInvalid, MatchOperationsErrors.ContestStatusInvalid);

    private static Func<Guid, Guid, Guid, JsonElement, ChangeContestStatusHandler, GetFixtureHandler, IOptions<HttpJsonOptions>, HttpContext, CancellationToken,
        Task<Results<Ok<FixtureDetailResponse>, ProblemHttpResult>>> Move(ContestStatus status) =>
        (Guid competitionId, Guid editionId, Guid contestId, [FromBody] JsonElement body, ChangeContestStatusHandler handler, GetFixtureHandler read,
            IOptions<HttpJsonOptions> json, HttpContext httpContext, CancellationToken cancellationToken) =>
            HandleAsync(competitionId, editionId, contestId, status, body, handler, read, json.Value, httpContext, cancellationToken);

    private static async Task<Results<Ok<FixtureDetailResponse>, ProblemHttpResult>> HandleAsync(
        Guid competitionId,
        Guid editionId,
        Guid contestId,
        ContestStatus status,
        JsonElement body,
        ChangeContestStatusHandler handler,
        GetFixtureHandler read,
        HttpJsonOptions json,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!RowVersion.TryReadIfMatch(httpContext.Request, out var ifMatch, out var malformed))
        {
            return malformed;
        }

        if (!StrictJsonBody.TryRead<ChangeContestStatusRequest>(
                body, json.SerializerOptions, CommonErrors.InvalidRequest, out var request, out var unreadable))
        {
            return unreadable;
        }

        if (await httpContext.ValidateRequestAsync(request, CommonErrors.InvalidRequest) is { } invalid)
        {
            return invalid;
        }

        var moved = await handler.HandleAsync(competitionId, editionId, contestId, status, request, ifMatch, cancellationToken);
        if (moved.IsFailure)
        {
            return moved.Error.ToProblem();
        }

        // Committed: a client hanging up now changes nothing.
        var changed = await read.HandleAsync(competitionId, editionId, contestId, CancellationToken.None);
        changed.Value.SetETag(httpContext.Response);
        return TypedResults.Ok(changed.Value);
    }
}
